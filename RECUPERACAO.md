# FraDrive 2.0.0.21 · Instalação e recuperação pessoal

[Pacote de referência](https://github.com/Franerd/FraDrive-2.0/releases/tag/v2.0.0.21-preview) · [Site](https://fradrive.fracommander.uk/#instalar)

## Instalar ou atualizar

1. Use Windows x64 com [.NET Desktop Runtime 10 x64](https://dotnet.microsoft.com/download/dotnet/10.0) e [WinFsp](https://winfsp.dev/rel/). Baixe o ZIP e confira o SHA-256 no PowerShell.
2. Extraia o pacote e confira o executável. Se o valor divergir, interrompa a instalação. Esta versão não tem assinatura Authenticode. O hash identifica a cópia conferida, sem autenticar o editor.
3. Antes de atualizar, encerre edições, aguarde a fila zerar e abra os arquivos importantes no provedor. Desmonte as unidades e escolha **Sair** pela bandeja. Se o processo continuar, confira a fila.
4. Execute o instalador no mesmo perfil. Deixe a desinstalação limpa desmarcada se precisar manter contas e configurações. A atualização desta versão é manual.
5. Na primeira abertura, confira a conta e a letra em leitura. Habilite escrita apenas quando necessário. No Google Drive com escrita, o acesso pode abranger toda a unidade. Para um ZIP grande use **Enviar ZIP**, mantenha a origem disponível e aguarde a conferência final.

```powershell
Get-FileHash .\FraDrive-2.0.0.21-Windows-x64.zip -Algorithm SHA256
Get-FileHash .\FraDrive-2.0.0.21-lab.exe -Algorithm SHA256
```

| Arquivo | SHA-256 |
|---|---|
| ZIP | `9DC53EE8904052065EE9EDB5CA6961046F580121BAE58A50C4B3C359A24AD863` |
| Instalador | `DB7E811CAE1DD963D39589CE7FF8E23E841ADBBF5C40C66E326623D6AF154451` |

## Se algo falhar

| Sintoma | Ação |
|---|---|
| Unidade não voltou | Abra o painel, confira se a letra está livre e confirme a identidade antes de autorizar de novo. Não crie outro perfil por cima de uma fila pendente. |
| Envio comum interrompido | Preserve a origem. Restabeleça a rede, confira a mesma conta e o mesmo modo. Deixe o FraDrive terminar a fila e compare o destino pelo provedor. Se houver erro, mantenha o cache intacto. |
| Enviar ZIP interrompido | Confira a pasta exclusiva no Meu Drive. A retomada desse envio após encerrar o processo não é garantida. Verifique se o arquivo já existe e está íntegro antes de repetir. |
| Pouco espaço | Pause a entrada de novos arquivos. Feche editores e deixe os envios pendentes terminarem. Arquivos abertos ou pendentes podem exceder os limites de cache. |
| Falha no instalador | Preserve o perfil e a instalação. Verifique os pré-requisitos e tente reinstalar a mesma versão verificada depois de resolver a fila. Não substitua manualmente arquivos da pasta do aplicativo. |

Se houver arquivos locais sem confirmação, não apague o cache nem use limpeza. Com o aplicativo encerrado, preserve uma cópia privada de `%LOCALAPPDATA%\FraDrive2` e das sessões existentes em `%LOCALAPPDATA%\FraDrive2Dev\Sessions`. Não compartilhe esses dados. O cache pode conter conteúdo em claro. Sessões protegidas pelo Windows podem depender do perfil original. Uma cópia local não garante recuperação em outro computador.

A limpeza remove dados locais do perfil. Para retirar uma autorização remota, revise também o acesso no provedor.

[WinFsp - Windows File System Proxy, Copyright (C) Bill Zissimopoulos](https://github.com/winfsp/winfsp)
