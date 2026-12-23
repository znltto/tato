<p align="center"><img src="docs/banner.png" alt="Tato: seu iPhone no Windows. Você e a sua IA tocam nele." width="100%"></p>

<p align="center">
  <a href="../../releases/latest"><b>Baixar para Windows</b></a> ·
  <a href="#como-usar">Como usar</a> ·
  <a href="#conectar-uma-ia">Conectar uma IA</a> ·
  <a href="#como-funciona">Como funciona</a>
</p>

O Tato mostra a tela do iPhone em uma janela do Windows e deixa você mexer nele com o mouse e o teclado do PC. Se você permitir, uma IA como o Claude ou o Codex também vê a tela, toca e digita.

É gratuito, de código aberto, e não instala nada no iPhone. Não precisa de cabo, de jailbreak nem de conta.

## O que ele faz

- **Tela ao vivo, até 60 quadros por segundo**, pelo Espelhar Tela que o iPhone já tem.
- **Mouse e teclado do PC no iPhone**, por Bluetooth: tocar, segurar, arrastar, rolar e digitar.
- **Pronto para IAs**, pelo protocolo MCP. Funciona com o Claude Code e o Codex.
- **Você decide o que a IA pode fazer:** Nada, Só ver ou Ver e tocar. O Tato sempre abre em Nada.

<p align="center"><img src="docs/app.png" alt="Janela do Tato com o iPhone ao vivo, o acesso da IA e a lista de atividade" width="720"></p>
<p align="center"><sub>A tela do iPhone nesta foto é uma ilustração.</sub></p>

## Como usar

**Você precisa de:** Windows 10 ou 11 de 64 bits com Bluetooth, e um iPhone na mesma rede Wi-Fi do PC.

1. Baixe o `Tato-windows-x64.zip` em [Releases](../../releases/latest), extraia a pasta inteira e abra o `Tato.exe`.
2. Siga o passo a passo na janela. Ele cuida de três coisas:
   - **Toque:** em Ajustes › Bluetooth, no iPhone, toque no nome do seu PC.
   - **Imagem:** na Central de Controle, toque em Espelhar Tela, escolha **Tato** e digite o código.
   - **Cursor:** em Ajustes › Acessibilidade › Toque, ligue o AssistiveTouch.

O Windows pode mostrar dois avisos na primeira vez. O do SmartScreen aparece porque o programa ainda não tem assinatura digital. O do firewall é para o iPhone conseguir enviar a imagem: libere só em redes privadas.

## Conectar uma IA

No Tato, em **Conectar uma IA**, clique em **Claude Code** ou **Codex**. O comando já vai copiado com o caminho certo. Cole no terminal. Ele é parecido com um destes:

```powershell
claude mcp add --scope user tato -- "C:\Tato\Tato.exe" --mcp
```

```powershell
codex mcp add tato -- "C:\Tato\Tato.exe" --mcp
```

Depois escolha **Só ver** ou **Ver e tocar** no Tato e peça, por exemplo: *"abre a Calculadora no meu iPhone e soma 12 com 34"*.

| Ferramenta | O que faz |
|---|---|
| `ver_tela` | Mostra a tela atual |
| `estado` | Diz o que está conectado e liberado |
| `tocar` | Toca ou segura em um ponto |
| `arrastar` | Arrasta de um ponto a outro |
| `digitar` | Digita no campo selecionado |
| `tecla` | Aperta teclas como Enter e Apagar, ou abre a busca |
| `inicio` | Vai para a Tela de Início |

### Antes de liberar o acesso

- Com **Ver e tocar**, a IA alcança tudo o que está na tela, inclusive conversas, e-mails e bancos. Fique por perto e volte para **Nada** quando terminar.
- As imagens que a IA pede vão para o serviço dela (Anthropic, OpenAI ou outro). O Tato não tem servidor e não envia nada para nós.
- Um texto na tela pode tentar dar ordens para a IA. Não deixe a IA sozinha em mensagens ou sites de desconhecidos.
- Se a tela mudar depois da última imagem que a IA viu, o Tato recusa o toque e pede que ela olhe de novo. Isso reduz toques no lugar errado, mas não garante que eles nunca aconteçam.

## Como funciona

```mermaid
flowchart LR
    iPhone -- "imagem, por AirPlay" --> UxPlay --> Tato
    Tato -- "toque e teclado, por Bluetooth" --> iPhone
    IA["Claude Code, Codex"] <-- "MCP, no próprio PC" --> Tato
```

- **Imagem:** o [UxPlay](https://github.com/FDH2/UxPlay) recebe o AirPlay em um processo separado, e o Tato encaixa o vídeo na janela.
- **Toque:** para o iPhone, o PC vira um mouse e um teclado Bluetooth comuns.
- **IA:** o `Tato.exe --mcp` conversa com a janela aberta por um canal local do Windows.

## Limitações

- Testado até agora em um iPhone 17 Pro com Windows 11. Se usar em outro modelo, [conte como foi](../../issues).
- Sem som: ele continua saindo no iPhone.
- Apps de vídeo com proteção contra cópia podem aparecer pretos.
- A digitação usa o teclado ABNT2 por padrão. As IAs também podem usar o americano.
- O app do ChatGPT no celular e no navegador não acessa programas do PC. Use o Codex.

## Compilar

<details>
<summary>Passos para quem quer mexer no código</summary>

Você precisa do Visual Studio 2022 (ou Build Tools) com o SDK do Windows, e do [MSYS2](https://www.msys2.org).

No terminal **MSYS2 UCRT64**, dentro da pasta do projeto:

```bash
bash receptor/compilar.sh
```

Depois, no PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File compilar.ps1
```

```powershell
powershell -ExecutionPolicy Bypass -File empacotar.ps1
```

O resultado fica em `dist`.

| Arquivo | Conteúdo |
|---|---|
| `src/App.cs` | Janela, vídeo e passo a passo |
| `src/Hid.cs` | Mouse e teclado Bluetooth |
| `src/Ia.cs` | Ferramentas para IAs |
| `receptor/tato.patch` | Alterações feitas no UxPlay |

</details>

## Licença e créditos

O código do Tato usa a [licença MIT](LICENSE). O receptor de imagem é o [UxPlay](https://github.com/FDH2/UxPlay), sob a GPL-3.0, com as alterações de [`receptor/tato.patch`](receptor/tato.patch). O pacote também traz o [GStreamer](https://gstreamer.freedesktop.org) e outras bibliotecas, listadas em `receptor/licencas`. A fonte é a [Inter](https://rsms.me/inter/), sob a OFL.

iPhone e AirPlay são marcas da Apple. O Tato é um projeto independente, sem ligação com a Apple, a Anthropic ou a OpenAI.
