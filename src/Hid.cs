// PC como mouse + teclado Bluetooth LE (HID over GATT). Relatorios: 1 mouse relativo, 2 teclado, 3 ponteiro absoluto, 4 teclas de midia.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Foundation;

sealed class Hid : IDisposable
{
    static readonly byte[] Map = {
        // 1: mouse relativo
        0x05,0x01,0x09,0x02,0xA1,0x01,0x85,0x01,0x09,0x01,0xA1,0x00,
        0x05,0x09,0x19,0x01,0x29,0x03,0x15,0x00,0x25,0x01,0x95,0x03,0x75,0x01,0x81,0x02,0x95,0x01,0x75,0x05,0x81,0x03,
        0x05,0x01,0x09,0x30,0x09,0x31,0x16,0x01,0x80,0x26,0xFF,0x7F,0x75,0x10,0x95,0x02,0x81,0x06,
        0x09,0x38,0x15,0x81,0x25,0x7F,0x75,0x08,0x95,0x01,0x81,0x06,0xC0,0xC0,
        // 2: teclado
        0x05,0x01,0x09,0x06,0xA1,0x01,0x85,0x02,0x05,0x07,0x19,0xE0,0x29,0xE7,0x15,0x00,0x25,0x01,0x75,0x01,0x95,0x08,0x81,0x02,
        0x95,0x01,0x75,0x08,0x81,0x03,0x19,0x00,0x2A,0xFF,0x00,0x15,0x00,0x26,0xFF,0x00,0x75,0x08,0x95,0x06,0x81,0x00,0xC0,
        // 3: ponteiro absoluto (0 a 32767)
        0x05,0x01,0x09,0x02,0xA1,0x01,0x85,0x03,0x09,0x01,0xA1,0x00,
        0x05,0x09,0x19,0x01,0x29,0x03,0x15,0x00,0x25,0x01,0x95,0x03,0x75,0x01,0x81,0x02,0x95,0x01,0x75,0x05,0x81,0x03,
        0x05,0x01,0x09,0x30,0x09,0x31,0x15,0x00,0x26,0xFF,0x7F,0x75,0x10,0x95,0x02,0x81,0x02,0xC0,0xC0,
        // 4: controle de midia (Inicio, volume)
        0x05,0x0C,0x09,0x01,0xA1,0x01,0x85,0x04,0x15,0x00,0x26,0xFF,0x03,0x19,0x00,0x2A,0xFF,0x03,0x75,0x10,0x95,0x01,0x81,0x00,0xC0 };

    public event Action<string> Log = delegate { };
    public event Action Changed = delegate { };

    readonly Dictionary<int, GattLocalCharacteristic> reports = new Dictionary<int, GattLocalCharacteristic>();
    readonly Dictionary<int, byte[]> last = new Dictionary<int, byte[]> { { 1, new byte[6] }, { 2, new byte[8] }, { 3, new byte[5] }, { 4, new byte[2] } };
    readonly object gate = new object();
    readonly LinkedList<KeyValuePair<int, byte[]>> queue = new LinkedList<KeyValuePair<int, byte[]>>();
    readonly SemaphoreSlim signal = new SemaphoreSlim(0);
    GattServiceProvider provider;
    volatile bool closed;
    DateTime pairUntil = DateTime.MinValue, lastTry;
    Task pairing;
    string pairingId;

    public bool Connected { get { GattLocalCharacteristic c; return reports.TryGetValue(1, out c) && c.SubscribedClients.Count > 0; } }
    public int SecondsToPair { get { return Math.Max(0, (int)(pairUntil - DateTime.UtcNow).TotalSeconds); } }
    public void AllowPairing() { pairUntil = DateTime.UtcNow.AddMinutes(5); Changed(); }

    static Guid Id(ushort s) { return new Guid(s, 0, 0x1000, 0x80, 0, 0, 0x80, 0x5f, 0x9b, 0x34, 0xfb); }

    static async Task<GattLocalCharacteristic> Add(GattLocalService svc, ushort id, GattCharacteristicProperties props, bool openRead)
    {
        var r = await svc.CreateCharacteristicAsync(Id(id), new GattLocalCharacteristicParameters {
            CharacteristicProperties = props,
            ReadProtectionLevel = openRead ? GattProtectionLevel.Plain : GattProtectionLevel.EncryptionRequired,
            WriteProtectionLevel = GattProtectionLevel.EncryptionRequired });
        if (r.Error != BluetoothError.Success) throw new Exception("Bluetooth " + id.ToString("X4") + ": " + r.Error);
        return r.Characteristic;
    }

    public async Task Start()
    {
        var res = await GattServiceProvider.CreateAsync(Id(0x1812));
        if (res.Error != BluetoothError.Success) throw new Exception("Bluetooth indisponivel: " + res.Error);
        provider = res.ServiceProvider;
        var svc = provider.Service;
        Serve(await Add(svc, 0x2A4A, GattCharacteristicProperties.Read, true), () => new byte[] { 0x11, 0x01, 0x00, 0x03 });
        Serve(await Add(svc, 0x2A4B, GattCharacteristicProperties.Read, true), () => Map);
        var control = await Add(svc, 0x2A4C, GattCharacteristicProperties.WriteWithoutResponse, true);
        control.WriteRequested += async (s, e) => { var d = e.GetDeferral(); try { await e.GetRequestAsync(); } catch { } finally { d.Complete(); } };
        byte mode = 1;
        var protocol = await Add(svc, 0x2A4E, GattCharacteristicProperties.Read | GattCharacteristicProperties.WriteWithoutResponse, true);
        Serve(protocol, () => new byte[] { mode });
        protocol.WriteRequested += async (s, e) => { var d = e.GetDeferral(); try { var q = await e.GetRequestAsync(); if (q != null && q.Value.Length > 0) mode = q.Value.ToArray()[0]; } catch { } finally { d.Complete(); } };
        for (int n = 1; n <= 4; n++)
        {
            int id = n;
            var ch = await Add(svc, 0x2A4D, GattCharacteristicProperties.Read | GattCharacteristicProperties.Notify, false);
            var dr = await ch.CreateDescriptorAsync(Id(0x2908), new GattLocalDescriptorParameters { StaticValue = new byte[] { (byte)id, 1 }.AsBuffer(), ReadProtectionLevel = GattProtectionLevel.Plain });
            if (dr.Error != BluetoothError.Success) throw new Exception("Bluetooth 2908: " + dr.Error);
            Serve(ch, () => { lock (gate) return last[id]; });
            ch.SubscribedClientsChanged += (s, e) => { Log("Relatorio " + id + ": " + s.SubscribedClients.Count + " aparelho(s)"); if (id == 3 && s.SubscribedClients.Count > 0) { var tune = Tune(); } Changed(); };
            reports[id] = ch;
        }
        provider.AdvertisementStatusChanged += (s, e) => Log("Anuncio Bluetooth: " + e.Status + " " + e.Error);
        provider.StartAdvertising(new GattServiceProviderAdvertisingParameters { IsConnectable = true, IsDiscoverable = true });
        var _ = Task.Run((Func<Task>)Pump);
    }

    // As descricoes sao legiveis sem criptografia para que este lado peca o pareamento na primeira leitura do iPhone;
    // do contrario o Windows espera uma confirmacao no PC ate expirar. Os toques e teclas seguem criptografados.
    void Serve(GattLocalCharacteristic ch, Func<byte[]> value)
    {
        ch.ReadRequested += async (s, e) =>
        {
            var d = e.GetDeferral();
            try
            {
                var q = await e.GetRequestAsync();
                if (q == null) return;
                await Task.WhenAny(EnsurePaired(e.Session.DeviceId.Id), Task.Delay(20000));
                var all = value(); int off = (int)Math.Min(q.Offset, (uint)all.Length);
                var part = new byte[all.Length - off]; Array.Copy(all, off, part, 0, part.Length);
                q.RespondWithValue(part.AsBuffer());
            }
            catch (Exception ex) { Log("Leitura: " + ex.Message); }
            finally { d.Complete(); }
        };
    }

    Task EnsurePaired(string id)
    {
        lock (gate)
        {
            if (pairing != null && !pairing.IsCompleted) return pairingId == id ? pairing : Task.FromResult(0);
            if (DateTime.UtcNow > pairUntil || DateTime.UtcNow - lastTry < TimeSpan.FromSeconds(5)) return Task.FromResult(0);
            lastTry = DateTime.UtcNow; pairingId = id;
            return pairing = Task.Run(() => Pair(id));
        }
    }

    async Task Pair(string id)
    {
        try
        {
            var info = await DeviceInformation.CreateFromIdAsync(id);
            if (info.Pairing.IsPaired) return;
            using (var dev = await BluetoothLEDevice.FromIdAsync(id))
            {
                if (dev == null || dev.ConnectionStatus != BluetoothConnectionStatus.Connected) return;
                int kind = dev.Appearance == null ? 0 : dev.Appearance.RawValue >> 6;
                if (kind != 0 && kind != 1) { Log("Pareamento ignorado: nao e celular"); return; }
                var custom = info.Pairing.Custom;
                TypedEventHandler<DeviceInformationCustomPairing, DevicePairingRequestedEventArgs> ok = (s, a) => a.Accept();
                custom.PairingRequested += ok;
                try
                {
                    var r = await custom.PairAsync(DevicePairingKinds.ConfirmOnly | DevicePairingKinds.ConfirmPinMatch | DevicePairingKinds.DisplayPin, DevicePairingProtectionLevel.Encryption);
                    Log("Pareamento: " + r.Status);
                    if (r.Status == DevicePairingResultStatus.Paired) pairUntil = DateTime.MinValue;
                }
                finally { custom.PairingRequested -= ok; }
            }
        }
        catch (Exception ex) { Log("Pareamento falhou: " + ex.Message); }
        Changed();
    }

    // Fila unica, para cliques e teclas chegarem em ordem. Movimentos seguidos com os mesmos botoes sao juntados.
    void Enqueue(int id, byte[] r)
    {
        if (!Connected) return;
        lock (gate)
        {
            var t = queue.Last;
            if (t != null && t.Value.Key == id && t.Value.Value[0] == r[0])
            {
                if (id == 3 && t.Previous != null && t.Previous.Value.Key == 3 && t.Previous.Value.Value[0] == r[0]) { t.Value = new KeyValuePair<int, byte[]>(id, r); return; }
                if (id == 1)
                {
                    int x = S(t.Value.Value, 1) + S(r, 1), y = S(t.Value.Value, 3) + S(r, 3), w = (sbyte)t.Value.Value[5] + (sbyte)r[5];
                    if (Math.Abs(x) < 32767 && Math.Abs(y) < 32767 && Math.Abs(w) < 127) { t.Value = new KeyValuePair<int, byte[]>(id, Rel(r[0], x, y, w)); return; }
                }
            }
            queue.AddLast(new KeyValuePair<int, byte[]>(id, r));
        }
        signal.Release();
    }

    static int S(byte[] b, int i) { return (short)(b[i] | b[i + 1] << 8); }
    static byte[] Rel(byte b, int x, int y, int w) { return new[] { b, (byte)x, (byte)(x >> 8), (byte)y, (byte)(y >> 8), (byte)(sbyte)w }; }

    // Movimentos vao em sequencia sem esperar cada confirmacao (ate InFlight por vez), para o arrasto ficar continuo.
    // Botoes e teclas esperam o que veio antes e a propria confirmacao, para nunca trocar de ordem.
    public int InFlight = 3, Gap = 15;
    byte sentButtons;
    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms); // sem isso as esperas do Windows saltam de 15 em 15 ms
    async Task Pump()
    {
        timeBeginPeriod(1);
        var flying = new Queue<Task>(); var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!closed)
        {
            await signal.WaitAsync();
            KeyValuePair<int, byte[]> item;
            lock (gate)
            {
                if (queue.Count == 0) continue;
                item = queue.First.Value; queue.RemoveFirst();
                var v = (byte[])item.Value.Clone();
                if (item.Key == 1) for (int i = 1; i < 6; i++) v[i] = 0;
                last[item.Key] = v;
            }
            bool move = item.Key == 3 && item.Value[0] == sentButtons;
            while (flying.Count >= (move ? InFlight : 1)) await flying.Dequeue();
            int rest = Gap - (int)clock.ElapsedMilliseconds; if (rest > 0) await Task.Delay(rest);
            clock.Restart();
            if (item.Key == 3) { sentButtons = item.Value[0]; CountDrag(sentButtons); }
            var t = Notify(item.Key, item.Value);
            if (move) flying.Enqueue(t); else await t;
        }
    }
    async Task Notify(int id, byte[] v) { try { await reports[id].NotifyValueAsync(v.AsBuffer()); } catch (Exception ex) { Log("Envio: " + ex.Message); } }

    // Resumo de cada arrasto no registro: quantas posicoes foram enviadas e em quanto tempo.
    int dragCount; System.Diagnostics.Stopwatch dragTime;
    void CountDrag(byte b)
    {
        if (b != 0) { if (dragTime == null) { dragTime = System.Diagnostics.Stopwatch.StartNew(); dragCount = 0; } dragCount++; }
        else if (dragTime != null) { if (dragCount > 3) Log("Arrasto: " + dragCount + " posições em " + dragTime.ElapsedMilliseconds + " ms"); dragTime = null; }
    }

    // Ritmo do radio: a fila do Windows aceita tudo na hora, entao enviar mais rapido que a conexao so acumula atraso.
    BluetoothLEDevice phone; BluetoothLEPreferredConnectionParametersRequest wish; string phoneId;
    public string Link = "desconhecido";
    public async Task Tune()
    {
        try
        {
            GattLocalCharacteristic c; if (!reports.TryGetValue(3, out c) || c.SubscribedClients.Count == 0) return;
            string id = c.SubscribedClients[0].Session.DeviceId.Id;
            if (phone == null || phoneId != id)
            {
                if (wish != null) { wish.Dispose(); wish = null; } if (phone != null) { phone.Dispose(); phone = null; }
                phone = await BluetoothLEDevice.FromIdAsync(id); phoneId = id; if (phone == null) return;
                phone.ConnectionParametersChanged += (s, e) => ReadLink();
                wish = phone.RequestPreferredConnectionParameters(BluetoothLEPreferredConnectionParameters.ThroughputOptimized);
                Log("Pedido de conexao rapida: " + wish.Status);
            }
            ReadLink();
        }
        catch (Exception ex) { Log("Ritmo do Bluetooth: " + ex.GetBaseException().Message); }
    }
    void ReadLink()
    {
        try
        {
            var q = phone.GetConnectionParameters(); double ms = q.ConnectionInterval * 1.25;
            string s = ms.ToString("0.##") + " ms, latencia " + q.ConnectionLatency; if (s != Link) { Link = s; Log("Ritmo do Bluetooth: " + s); }
            if (ms > 0) Gap = (int)Math.Ceiling(ms);
        }
        catch (Exception ex) { Link = ex.GetBaseException().Message; Log("Ritmo do Bluetooth: " + Link); }
    }

    // Diagnostico: le o ritmo atual da conexao.
    public async Task<string> Bench() { await Tune(); await Task.Delay(3000); ReadLink(); return "ritmo " + Link + "; intervalo de envio " + Gap + " ms"; }

    public void Relative(byte buttons, int dx, int dy, int wheel) { Enqueue(1, Rel(buttons, dx, dy, Math.Max(-127, Math.Min(127, wheel)))); }
    public void Absolute(byte buttons, double x, double y)
    {
        int a = (int)(Math.Max(0, Math.Min(1, x)) * 32767), b = (int)(Math.Max(0, Math.Min(1, y)) * 32767);
        Enqueue(3, new[] { buttons, (byte)a, (byte)(a >> 8), (byte)b, (byte)(b >> 8) });
    }
    public void Keys(byte modifiers, IList<byte> keys)
    {
        var r = new byte[8]; r[0] = modifiers;
        for (int i = 0; i < 6 && i < keys.Count; i++) r[2 + i] = keys[i];
        Enqueue(2, r);
    }
    public void Media(ushort usage) { Enqueue(4, new[] { (byte)usage, (byte)(usage >> 8) }); Enqueue(4, new byte[2]); }
    public void ReleaseAll()
    {
        Relative(0, 0, 0, 0); Keys(0, new byte[0]);
        byte[] p; lock (gate) { p = (byte[])last[3].Clone(); foreach (var q in queue) if (q.Key == 3) p = (byte[])q.Value.Clone(); }
        if (p[0] != 0) { p[0] = 0; Enqueue(3, p); }   // solta o dedo onde ele esta
    }

    public void Dispose() { closed = true; signal.Release(); if (provider != null) try { provider.StopAdvertising(); } catch { } }
}
