// Janela do Tato (WPF): hospeda o video do UxPlay e repassa mouse/teclado por Bluetooth.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Bitmap = System.Drawing.Bitmap;
using Path = System.IO.Path;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

static class Win
{
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr c, IntPtr p);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetLong(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetLong(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int w, int t, uint f);
    [DllImport("user32.dll")] public static extern bool EnableWindow(IntPtr h, bool e);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
    [DllImport("user32.dll")] public static extern int SetWindowRgn(IntPtr h, IntPtr r, bool redraw);
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] public struct Monitor { public int Size; public Rect Full, Work; public int Flags; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, int f);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(IntPtr m, ref Monitor i);
    [StructLayout(LayoutKind.Sequential)] public struct Pt { public int X, Y; }
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref Pt p);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
    // Centraliza a janela no monitor em que ela abriu, sem passar da area livre dele.
    public static void FitToMonitor(IntPtr h)
    {
        var i = new Monitor { Size = Marshal.SizeOf(typeof(Monitor)) }; Rect r;
        if (!GetMonitorInfo(MonitorFromWindow(h, 2), ref i) || !GetWindowRect(h, out r)) return;
        int mw = i.Work.R - i.Work.L, mh = i.Work.B - i.Work.T, w = Math.Min(r.R - r.L, mw - 32), t = Math.Min(r.B - r.T, mh - 32);
        SetWindowPos(h, IntPtr.Zero, i.Work.L + (mw - w) / 2, i.Work.T + (mh - t) / 2, w, t, 0x0014);
    }
    // Depois de arrastar para outro monitor: encolhe e reposiciona so se a janela nao couber na altura.
    public static void KeepInside(IntPtr h)
    {
        var i = new Monitor { Size = Marshal.SizeOf(typeof(Monitor)) }; Rect r;
        if (!GetMonitorInfo(MonitorFromWindow(h, 2), ref i) || !GetWindowRect(h, out r)) return;
        int t = Math.Min(r.B - r.T, i.Work.B - i.Work.T - 16), y = Math.Max(i.Work.T + 8, Math.Min(r.T, i.Work.B - t - 8));
        if (t != r.B - r.T) SetWindowPos(h, IntPtr.Zero, r.L, y, r.R - r.L, t, 0x0014);
    }
    [DllImport("user32.dll")] public static extern int SetThreadDpiHostingBehavior(int b);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateRoundRectRgn(int a, int b, int c, int d, int w, int h);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string n);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr j, int c, IntPtr i, uint n);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr j, IntPtr p);
    static IntPtr job;
    // O receptor termina junto com o aplicativo, mesmo que ele feche de forma inesperada.
    public static void DieWithMe(Process p)
    {
        if (job == IntPtr.Zero)
        {
            job = CreateJobObject(IntPtr.Zero, null);
            var info = Marshal.AllocHGlobal(144);
            for (int i = 0; i < 144; i++) Marshal.WriteByte(info, i, 0);
            Marshal.WriteInt32(info, 16, 0x2000); // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            SetInformationJobObject(job, 9, info, 144);
            Marshal.FreeHGlobal(info);
        }
        AssignProcessToJobObject(job, p.Handle);
    }
}

sealed class Janela
{
    public readonly Hid Hid = new Hid();
    public static string Demo;                        // --demo imagem.png: janela com dados ficticios, para fotos do projeto
    public static bool Test;                          // --teste-video: imagem de teste, sem Bluetooth nem iPhone
    public volatile int AiLevel;                      // 0 nada, 1 so ver, 2 ver e tocar
    public readonly Window W;
    readonly string pin = new Random(Guid.NewGuid().GetHashCode()).Next(1000, 10000).ToString();
    readonly string dir = AppDomain.CurrentDomain.BaseDirectory;
    readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
    readonly HashSet<byte> down = new HashSet<byte>();
    readonly object logGate = new object();
    readonly Border corpo, tela;
    readonly Grid area;
    IntPtr handle, video;
    Process receiver;
    public volatile int Fps, FpsMax;                  // quadros recebidos no ultimo segundo e o maximo desta conexao
    public string Size = "";
    double ratio = 498.0 / 1080;
    byte modifiers, buttons;
    DateTime aiSeen, copied;

    T F<T>(string n) where T : class { return (T)W.FindName(n); }
    static Brush C(string s) { return (Brush)new BrushConverter().ConvertFromString(s); }

    public Janela()
    {
        using (var s = typeof(Janela).Assembly.GetManifestResourceStream("Janela.xaml")) W = (Window)XamlReader.Load(s);
        W.Resources["Fonte"] = new FontFamily(new Uri(dir), "./fontes/#Inter, Segoe UI Variable Text, Segoe UI"); // copia propria, nao depende do Windows
        corpo = F<Border>("Corpo"); tela = F<Border>("Tela"); area = F<Grid>("Area");
        using (var s = typeof(Janela).Assembly.GetManifestResourceStream("marca.png")) F<Image>("Marca").Source = System.Windows.Media.Imaging.BitmapFrame.Create(s, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        F<TextBlock>("Codigo").Text = string.Join("\u2009", pin.ToCharArray());
        Click("Inicio", () => Hid.Media(0x223)); Click("VolMenos", () => Hid.Media(0xEA)); Click("VolMais", () => Hid.Media(0xE9));
        Click("Recarregar", StartReceiver); Click("Parear", () => { wantTouch = true; Hid.AllowPairing(); Tick(); });
        Click("GuiaBotao", () => { if (Hid.SecondsToPair > 0) { wantTouch = false; skipTouch = true; } else Hid.AllowPairing(); Tick(); });
        Click("CartaoBotao", () => { Mark("cursor-ok.txt"); Tick(); });
        Click("Minimizar", () => W.WindowState = WindowState.Minimized); Click("Fechar", W.Close);
        string exe = "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\" --mcp";
        Click("CopiarClaude", () => Copy("claude mcp add --scope user tato -- " + exe));
        Click("CopiarCodex", () => Copy("codex mcp add tato -- " + exe));
        for (int i = 0; i < 3; i++) { int n = i; F<RadioButton>("Ia" + n).Checked += (s, e) => SetAi(n); }
        SetAi(0);
        if (Test) F<RadioButton>("Ia1").IsChecked = true;   // no teste so existe a imagem de teste para ver

        area.SizeChanged += (s, e) => Fit(); W.StateChanged += (s, e) => W.Dispatcher.BeginInvoke((Action)Fit, DispatcherPriority.Loaded); W.DpiChanged += (s, e) => W.Dispatcher.BeginInvoke((Action)Fit, DispatcherPriority.Loaded);
        tela.MouseMove += (s, e) => Send(e.GetPosition(tela));
        tela.MouseDown += (s, e) => { if (video == IntPtr.Zero) return; tela.CaptureMouse(); Btn(e, true); };
        tela.MouseUp += (s, e) => { Btn(e, false); if (buttons == 0) tela.ReleaseMouseCapture(); };
        tela.LostMouseCapture += (s, e) => { if (buttons != 0) { buttons = 0; Hid.ReleaseAll(); } };
        tela.MouseWheel += (s, e) => { if (video != IntPtr.Zero) Hid.Relative(0, 0, 0, e.Delta / 120); };
        W.Deactivated += (s, e) => { down.Clear(); modifiers = 0; buttons = 0; Hid.ReleaseAll(); };
        Hid.Log += Log;
        timer.Tick += (s, e) => Tick();
        W.SourceInitialized += (s, e) => { handle = new WindowInteropHelper(W).Handle; HwndSource.FromHwnd(handle).AddHook(Hook); int round = 2, dark = 1; Win.DwmSetWindowAttribute(handle, 33, ref round, 4); Win.DwmSetWindowAttribute(handle, 20, ref dark, 4); };
        W.ContentRendered += (s, e) => { Win.FitToMonitor(handle); Fit(); };
        W.Loaded += async (s, e) =>
        {
            ComponentDispatcher.ThreadFilterMessage += Key;
            if (!File.Exists(Path.Combine(dir, "pareado.txt"))) Hid.AllowPairing();
            Fit(); if (TestGuide == "" || TestGuide == "cursor") StartReceiver(); Tick(); timer.Start();
            if (Demo != null) { F<RadioButton>("Ia2").IsChecked = true; foreach (var a in new[] { "vendo a tela", "arrastando", "tocando", "digitando", "tocando" }) AiActed(a); return; }
            new Thread(new PipeServer(this).Run) { IsBackground = true }.Start();
            if (Test) return;
            try { await Task.Run((Func<Task>)Hid.Start); Log("Bluetooth pronto"); }
            catch (Exception ex) { Log("ERRO " + ex.GetBaseException().Message); bluetoothError = ex.GetBaseException().Message; }
        };
        W.Closing += (s, e) => { Hid.ReleaseAll(); timer.Stop(); try { if (receiver != null && !receiver.HasExited) receiver.Kill(); } catch { } Hid.Dispose(); };
    }
    string bluetoothError, guide, card;
    bool wantTouch, skipTouch;
    public static string TestGuide = "";              // --teste-guia toque|tela|cursor: so mostra as instrucoes

    bool Has(string f) { return File.Exists(Path.Combine(dir, f)); }
    void Mark(string f) { if (TestGuide == "") try { File.WriteAllText(Path.Combine(dir, f), "ok"); } catch { } }

    // Uma linha numerada. O que estiver entre * fica em destaque; # vira o simbolo de Espelhar Tela.
    static UIElement Line(int n, string text, bool small)
    {
        double d = small ? 24 : 28; var g = new Grid { Margin = new Thickness(0, 0, 0, small ? 10 : 16) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(d + (small ? 12 : 14)) }); g.ColumnDefinitions.Add(new ColumnDefinition());
        var ball = new Border { Width = d, Height = d, CornerRadius = new CornerRadius(d / 2), Background = C("#2A2D33"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        ball.Child = new TextBlock { Text = n.ToString(), FontSize = small ? 12 : 13, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var t = new TextBlock { FontSize = small ? 13 : 15.5, LineHeight = small ? 19 : 23, TextWrapping = TextWrapping.Wrap, Foreground = C("#ABB1BC"), Margin = new Thickness(0, small ? 3 : 4, 0, 0) };
        var parts = text.Split('*');
        for (int i = 0; i < parts.Length; i++)
        {
            var bits = parts[i].Split('#');
            for (int k = 0; k < bits.Length; k++)
            {
                if (k > 0) t.Inlines.Add(new System.Windows.Documents.InlineUIContainer(MirrorIcon()) { BaselineAlignment = BaselineAlignment.Center });
                var r = new System.Windows.Documents.Run(bits[k]); if (i % 2 == 1) { r.Foreground = C("#F3F4F6"); r.FontWeight = FontWeights.Bold; } t.Inlines.Add(r);
            }
        }
        Grid.SetColumn(t, 1); g.Children.Add(ball); g.Children.Add(t); return g;
    }
    static UIElement MirrorIcon()
    {
        var c = new Canvas { Width = 23, Height = 17, Margin = new Thickness(1, 0, 5, 0) };
        var a = new Border { Width = 15, Height = 11, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1.8), BorderBrush = C("#F3F4F6") };
        var b = new Border { Width = 15, Height = 11, CornerRadius = new CornerRadius(3), Background = C("#F3F4F6"), BorderBrush = C("#15171A"), BorderThickness = new Thickness(1.2) };
        Canvas.SetLeft(b, 7); Canvas.SetTop(b, 6); c.Children.Add(a); c.Children.Add(b); return c;
    }

    // Um passo por vez: primeiro o toque (so na primeira vez), depois a tela. Avanca sozinho.
    void Guide(bool on, bool touch, int wait)
    {
        bool first = TestGuide == "" ? !Has("pareado.txt") : TestGuide == "toque";
        string g = on ? "" : !touch && !skipTouch && (first || wantTouch) && bluetoothError == null ? (wait > 0 || TestGuide != "" ? "toque" : "tempo") : "tela";
        if (g != guide)
        {
            guide = g; var lines = F<StackPanel>("GuiaLinhas"); lines.Children.Clear();
            F<StackPanel>("Guia").Visibility = g == "" ? Visibility.Collapsed : Visibility.Visible;
            F<TextBlock>("GuiaEtapa").Text = g != "tela" ? "PASSO 1 DE 2" : first ? "PASSO 2 DE 2" : "NO SEU IPHONE";
            F<TextBlock>("GuiaTitulo").Text = g == "toque" ? "Conecte o iPhone" : g == "tempo" ? "O tempo acabou" : "Mostre a tela";
            string[] t = g == "toque" ? new[] { "Abra *Ajustes*", "Toque em *Bluetooth*", "Escolha *" + Environment.MachineName + "*", "Toque em *Emparelhar*, se aparecer" }
                : g == "tela" ? new[] { "No *canto direito do topo*, deslize para baixo", "Toque em #*Espelhar Tela*", "Escolha *Tato*", "Digite o código, se ele pedir:" } : new string[0];
            for (int i = 0; i < t.Length; i++) lines.Children.Add(Line(i + 1, t[i], false));
            F<Border>("CaixaCodigo").Visibility = g == "tela" ? Visibility.Visible : Visibility.Collapsed;
            var b = F<Button>("GuiaBotao"); b.Visibility = g == "toque" || g == "tempo" ? Visibility.Visible : Visibility.Collapsed;
            b.Content = g == "tempo" ? "Tentar de novo" : "Pular, só quero ver"; b.Margin = new Thickness(g == "tempo" ? 0 : 42, g == "tempo" ? 0 : 6, 0, 0);
        }
        // Com a tela ja aparecendo, o que faltar vai para o cartao ao lado.
        string c = !on || Demo != null ? "" : TestGuide == "cursor" || (touch && !Has("cursor-ok.txt")) ? "cursor" : !touch && wantTouch && wait > 0 ? "toque" : "";
        if (c == card) return;
        card = c; F<Border>("GuiaToque").Visibility = c == "" ? Visibility.Collapsed : Visibility.Visible;
        F<TextBlock>("CartaoTitulo").Text = c == "cursor" ? "Falta só ligar o cursor" : "Conecte o iPhone";
        F<Button>("CartaoBotao").Visibility = c == "cursor" ? Visibility.Visible : Visibility.Collapsed;
        var cl = F<StackPanel>("CartaoLinhas"); cl.Children.Clear();
        string[] ct = c == "cursor" ? new[] { "Abra *Ajustes*", "Toque em *Acessibilidade*", "Toque em *Toque*", "Ligue o *AssistiveTouch*" } : new[] { "Abra *Ajustes*", "Toque em *Bluetooth*", "Escolha *" + Environment.MachineName + "*" };
        for (int i = 0; i < ct.Length; i++) cl.Children.Add(Line(i + 1, ct[i], true));
    }

    IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == 0x232 && W.WindowState == WindowState.Normal) W.Dispatcher.BeginInvoke((Action)(() => { Win.KeepInside(handle); Fit(); }), DispatcherPriority.Background); // WM_EXITSIZEMOVE
        return IntPtr.Zero;
    }

    void Click(string n, Action a) { F<Button>(n).Click += (s, e) => a(); }
    void Copy(string t)
    {
        try { Clipboard.SetText(t); F<TextBlock>("TextoConectar").Text = "Copiado. Cole no terminal e abra a IA de novo."; copied = DateTime.UtcNow; }
        catch { F<TextBlock>("TextoConectar").Text = "Não consegui copiar. Tente de novo."; }
    }

    void SetAi(int n)
    {
        AiLevel = n;
        F<TextBlock>("TextoIa").Text = n == 0 ? "Nenhuma IA vê ou toca no seu iPhone." : n == 1 ? "A IA vê a tela, mas não toca em nada." : "A IA vê a tela, toca e digita. Volte para Nada para parar na hora.";
        Log("Acesso da IA: " + n);
    }

    public void AiActed(string what)
    {
        aiSeen = DateTime.UtcNow; Log("IA: " + what);
        W.Dispatcher.BeginInvoke((Action)(() =>
        {
            F<TextBlock>("SemAtividade").Visibility = Visibility.Collapsed;
            var list = F<StackPanel>("Atividade"); var row = new DockPanel { Margin = new Thickness(0, 0, 0, 9) };
            var t = new TextBlock { FontSize = 13, Text = DateTime.Now.ToString("HH:mm:ss"), Foreground = C("#6F7580"), Width = 70 }; DockPanel.SetDock(t, Dock.Left); row.Children.Add(t);
            row.Children.Add(new TextBlock { FontSize = 13, Text = char.ToUpper(what[0]) + what.Substring(1), TextTrimming = TextTrimming.CharacterEllipsis });
            list.Children.Insert(0, row); while (list.Children.Count > 40) list.Children.RemoveAt(40);
        }));
    }

    public void Log(string s)
    {
        try { lock (logGate) File.AppendAllText(Path.Combine(dir, "registro.log"), DateTime.Now.ToString("dd/MM HH:mm:ss ") + s + "\r\n"); } catch { }
    }

    // O receptor fica em receptor\uxplay.exe. Para desenvolver, receptor.txt aponta outro uxplay.exe (linha 1) e a pasta das DLLs (linha 2).
    ProcessStartInfo ReceiverInfo(string args)
    {
        string home = Path.Combine(dir, "receptor"), exe = Path.Combine(home, "uxplay.exe"), libs = home, custom = Path.Combine(dir, "receptor.txt");
        bool own = !File.Exists(custom);
        if (!own) { var l = File.ReadAllLines(custom); exe = l[0].Trim(); libs = l.Length > 1 ? l[1].Trim() : Path.GetDirectoryName(exe); }
        var si = new ProcessStartInfo(Test ? Path.Combine(libs, "gst-launch-1.0.exe") : exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
        si.EnvironmentVariables["PATH"] = libs + ";" + si.EnvironmentVariables["PATH"];
        if (own)
        {
            si.EnvironmentVariables["GST_PLUGIN_SYSTEM_PATH_1_0"] = Path.Combine(home, "plugins");
            si.EnvironmentVariables["GST_PLUGIN_PATH_1_0"] = "";
            si.EnvironmentVariables["GST_REGISTRY_1_0"] = Path.Combine(dir, "receptor-indice.bin");
            si.EnvironmentVariables["GST_REGISTRY_FORK"] = "no";
        }
        return si;
    }

    void StartReceiver()
    {
        try { if (receiver != null && !receiver.HasExited) receiver.Kill(); } catch { }
        video = IntPtr.Zero;
        var si = ReceiverInfo(Test
            ? File.Exists(Demo) ? "filesrc location=\"" + Demo.Replace("\\", "/") + "\" ! pngdec ! videoconvert ! imagefreeze is-live=true ! video/x-raw,framerate=10/1 ! d3d11upload ! d3d11videosink" : "videotestsrc pattern=smpte is-live=true ! video/x-raw,width=498,height=1080,framerate=30/1 ! d3d11upload ! d3d11videosink"
            : "-n \"Tato\" -nh -pin " + pin + " -reg \"" + Path.Combine(dir, "iphones-autorizados.txt") + "\" -p -as 0 -vs d3d11videosink -vd d3d11h264dec -vc d3d11convert -vsync no -fps 60 -s 2622x2622@60 -nohold");
        si.EnvironmentVariables["__COMPAT_LAYER"] = "HighDpiAware"; // sem isso o Windows estica o video em monitores com zoom
        try
        {
            receiver = Process.Start(si); Win.DieWithMe(receiver);
            DataReceivedEventHandler read = (s, e) =>
            {
                if (e.Data == null) return;
                if (e.Data.StartsWith("TATO_FPS ")) { int f; if (int.TryParse(e.Data.Substring(9), out f)) { Fps = f; if (f > FpsMax) FpsMax = f; } return; }
                var m = Regex.Match(e.Data, @"geometry is \(w,h\)=\((\d+),(\d+)\)");
                if (m.Success) { FpsMax = 0; Size = m.Groups[1].Value + "x" + m.Groups[2].Value; double r = double.Parse(m.Groups[1].Value) / double.Parse(m.Groups[2].Value); W.Dispatcher.BeginInvoke((Action)(() => { ratio = r; Fit(); })); }
                if (m.Success || Regex.IsMatch(e.Data, "rror|starting mirroring|connection request")) Log("Imagem: " + Regex.Replace(e.Data, @" with deviceID.*", ""));
            };
            receiver.OutputDataReceived += read; receiver.ErrorDataReceived += read;
            receiver.BeginOutputReadLine(); receiver.BeginErrorReadLine();
        }
        catch (Exception ex) { Log("ERRO receptor: " + ex.Message); }
    }

    void Tick()
    {
        if (video != IntPtr.Zero && !Win.IsWindow(video)) video = IntPtr.Zero;
        if (video == IntPtr.Zero && receiver != null && !receiver.HasExited)
        {
            IntPtr found = IntPtr.Zero; int want = receiver.Id;
            Win.EnumWindows((h, l) =>
            {
                int pid; Win.GetWindowThreadProcessId(h, out pid);
                if (pid != want || !Win.IsWindowVisible(h)) return true;
                var t = new StringBuilder(128); Win.GetWindowText(h, t, 128);
                if (t.ToString().IndexOf("renderer", StringComparison.OrdinalIgnoreCase) < 0) return true;
                found = h; return false;
            }, IntPtr.Zero);
            if (found != IntPtr.Zero)
            {
                long st = Win.GetLong(found, -16).ToInt64();
                Win.SetLong(found, -16, new IntPtr((st & ~0x80CF0000L) | 0x40000000L)); // vira janela filha, sem moldura
                Win.SetParent(found, handle);
                Win.EnableWindow(found, false);              // o mouse passa direto para a nossa janela
                video = found; Fit();
            }
        }
        KeepVideoInPlace();
        bool on = video != IntPtr.Zero, touch = Hid.Connected || Demo != null; int wait = Hid.SecondsToPair;
        if (touch) wantTouch = false;
        Guide(on, touch, wait);
        F<Ellipse>("LuzImagem").Fill = C(on ? "#45D18A" : "#4A4E57"); F<TextBlock>("TextoImagem").Text = on ? "Ao vivo" : "Esperando o iPhone";
        F<Ellipse>("LuzToque").Fill = C(touch ? "#45D18A" : wait > 0 ? "#FF9C85" : "#4A4E57");
        F<TextBlock>("TextoToque").Text = bluetoothError != null ? "O Bluetooth do PC não iniciou" : touch ? "Conectado por Bluetooth" : wait > 0 ? "Esperando o iPhone" : "Desconectado";
        F<Button>("Parear").Visibility = touch || wait > 0 ? Visibility.Collapsed : Visibility.Visible;
        foreach (var n in new[] { "Inicio", "VolMenos", "VolMais" }) F<Button>(n).IsEnabled = touch;
        corpo.BorderBrush = C(DateTime.UtcNow - aiSeen < TimeSpan.FromSeconds(2.5) ? "#FF9C85" : "#3A3D44");
        if (copied != default(DateTime) && DateTime.UtcNow - copied > TimeSpan.FromSeconds(6)) { copied = default(DateTime); F<TextBlock>("TextoConectar").Text = "Clique para copiar e cole no terminal."; }
        if (touch && !Has("pareado.txt")) Mark("pareado.txt");
    }

    // O video vem de outro processo e pode sair do lugar ao minimizar ou trocar de monitor: confere e reencaixa.
    Int32Rect place;
    void KeepVideoInPlace()
    {
        if (video == IntPtr.Zero || W.WindowState == WindowState.Minimized) return;
        var o = new Win.Pt(); Win.Rect r;
        if (!Win.ClientToScreen(handle, ref o) || !Win.GetWindowRect(video, out r)) return;
        if (Math.Abs(r.L - o.X - place.X) > 2 || Math.Abs(r.T - o.Y - place.Y) > 2 || Math.Abs(r.R - r.L - place.Width) > 2 || Math.Abs(r.B - r.T - place.Height) > 2) Fit();
    }

    // Ajusta o celular desenhado ao formato da tela e encaixa o video dentro dele.
    void Fit()
    {
        const double edge = 22; // moldura: 2 de contorno + 9 de margem, dos dois lados
        double h = Math.Max(100, area.ActualHeight - edge), w = h * ratio;
        if (w > area.ActualWidth - edge) { w = Math.Max(60, area.ActualWidth - edge); h = w / ratio; }
        corpo.Width = Math.Round(w) + edge; corpo.Height = Math.Round(h) + edge;
        if (video == IntPtr.Zero || W.WindowState == WindowState.Minimized) return; // minimizada, a posicao na tela nao vale
        W.UpdateLayout();
        var m = PresentationSource.FromVisual(W).CompositionTarget.TransformToDevice;
        var a = m.Transform(tela.TranslatePoint(new Point(0, 0), W)); var z = m.Transform(new Point(tela.ActualWidth, tela.ActualHeight));
        int pw = (int)Math.Round(z.X), ph = (int)Math.Round(z.Y), arc = (int)(88 * m.M11);
        place = new Int32Rect((int)Math.Round(a.X), (int)Math.Round(a.Y), pw, ph);
        Win.SetWindowPos(video, IntPtr.Zero, place.X, place.Y, pw, ph, 0x0050);
        Win.SetWindowRgn(video, Win.CreateRoundRectRgn(0, 0, pw + 1, ph + 1, arc, arc), true);
    }

    void Send(Point p)
    {
        if (video == IntPtr.Zero) return;
        Hid.Absolute(buttons, p.X / tela.ActualWidth, p.Y / tela.ActualHeight);
    }

    void Btn(MouseButtonEventArgs e, bool press)
    {
        byte b = e.ChangedButton == MouseButton.Left ? (byte)1 : e.ChangedButton == MouseButton.Right ? (byte)2 : e.ChangedButton == MouseButton.Middle ? (byte)4 : (byte)0;
        byte old = buttons;
        buttons = press ? (byte)(buttons | b) : (byte)(buttons & ~b);
        if (old != buttons) Send(e.GetPosition(tela));
    }

    // Teclado: repassa a tecla fisica. Ctrl vira Command, para Ctrl+C/V funcionarem no iPhone.
    void Key(ref MSG m, ref bool handled)
    {
        if (m.message != 0x100 && m.message != 0x101 && m.message != 0x104 && m.message != 0x105) return;
        if (!W.IsActive || video == IntPtr.Zero || !Hid.Connected) return;
        bool press = m.message == 0x100 || m.message == 0x104;
        long l = m.lParam.ToInt64(); int scan = (int)(l >> 16) & 0xFF; bool ext = (l >> 24 & 1) == 1;
        if (m.wParam.ToInt64() == 0x73 && (l >> 29 & 1) == 1) return; // Alt+F4 fecha o aplicativo
        handled = true;
        byte mod = 0;
        if (scan == 0x1D) mod = ext ? (byte)0x10 : (byte)0x08;
        else if (scan == 0x2A) mod = 0x02; else if (scan == 0x36) mod = 0x20;
        else if (scan == 0x38) { mod = ext ? (byte)0x40 : (byte)0x04; if (ext) modifiers &= 0xF7; } // AltGr gera um Ctrl falso
        if (mod != 0) modifiers = press ? (byte)(modifiers | mod) : (byte)(modifiers & ~mod);
        else
        {
            byte u = Teclas.FromScan(scan, ext);
            if (u == 0 || (press ? !down.Add(u) : !down.Remove(u))) return;
        }
        Hid.Keys(modifiers, new List<byte>(down));
    }

    // Foto da tela do iPhone, mesmo com a janela coberta por outras.
    public Bitmap Shot()
    {
        return (Bitmap)W.Dispatcher.Invoke((Func<Bitmap>)(() =>
        {
            if (video == IntPtr.Zero) return null;
            if (W.WindowState == WindowState.Minimized) { Win.ShowWindow(handle, 4); Fit(); }
            var m = PresentationSource.FromVisual(W).CompositionTarget.TransformToDevice;
            var b = new Bitmap((int)Math.Round(tela.ActualWidth * m.M11), (int)Math.Round(tela.ActualHeight * m.M22));
            using (var g = System.Drawing.Graphics.FromImage(b)) { var dc = g.GetHdc(); Win.PrintWindow(video, dc, 2); g.ReleaseHdc(dc); }
            return b;
        }));
    }
}

static class Program
{
    [STAThread]
    static int Main(string[] a)
    {
        if (a.Length > 0 && a[0] == "--mcp") return Mcp.Run();
        bool first;
        using (var one = new Mutex(true, "Tato-app", out first))
        {
            if (!first && !(a.Length > 1 && a[0] == "--demo")) { MessageBox.Show("O Tato já está aberto.", "Tato"); return 0; }
            Win.SetThreadDpiHostingBehavior(1); // o video vem de outro processo, com outra escala de tela
            if (a.Length > 1 && a[0] == "--teste-guia") Janela.TestGuide = a[1];
            if (a.Length > 1 && a[0] == "--demo") { Janela.Demo = a[1]; Janela.Test = true; var demo = new Janela().W; demo.ShowActivated = false; return new Application().Run(demo); }
            Janela.Test = Janela.TestGuide != "" || a.Length > 0 && a[0] == "--teste-video";
            return new Application().Run(new Janela().W);
        }
    }
}
