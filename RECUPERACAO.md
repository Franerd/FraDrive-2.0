# FraDrive 2.0.0.24 · Instalação e recuperação pessoal

[Pacote de referência](https://github.com/Franerd/FraDrive-2.0/releases/tag/v2.0.0.24) · [Site](https://fradrive.fracommander.uk/#instalar)

## Instalar ou atualizar

1. Use Windows x64 com [.NET Desktop Runtime 10 x64](https://dotnet.microsoft.com/download/dotnet/10.0) e [WinFsp](https://winfsp.dev/rel/). Baixe o ZIP e confira o SHA-256 no PowerShell.
2. Extraia o pacote e confira o executável. Se o valor divergir, interrompa a instalação. Esta versão não tem assinatura Authenticode. O hash identifica a cópia conferida, sem autenticar o editor.
3. Antes de atualizar, encerre edições, aguarde a fila zerar e abra os arquivos importantes no provedor. Desmonte as unidades e escolha **Sair** pela bandeja. Se o processo continuar, confira a fila.
4. Execute o instalador no mesmo perfil. Deixe a desinstalação limpa desmarcada se precisar manter contas e configurações. Ao escolher Sair na bandeja, o FraDrive verifica se há uma versão estável mais recente no GitHub. A instalação automática exige um manifesto com assinatura Ed25519 válida e a conferência do SHA-256 do pacote. Para desativar, desmarque “Atualizar automaticamente ao sair” na bandeja.
5. Na primeira abertura, confira a conta e a letra em leitura. Habilite escrita apenas quando necessário. No Google Drive com escrita, o acesso pode abranger toda a unidade. Para um ZIP grande use **Enviar ZIP**, mantenha a origem disponível e aguarde a conferência final.

```powershell
Get-FileHash .\FraDrive-2.0.0.24-Windows-x64.zip -Algorithm SHA256
Get-FileHash .\FraDrive-2.0.0.24-Windows-x64.exe -Algorithm SHA256
```

| Arquivo | SHA-256 |
|---|---|
| ZIP | `0613FE37E44A526F1F2B73717DDCCC2057392FE35D50F19498EE756D77B2382A` |
| Instalador | `8AFEA280EE90C4B8E648D4BED9F86020691C2D0B436E4BBD5449A6352604AE7F` |

## Se algo falhar

| Sintoma | Ação |
|---|---|
| Unidade não voltou | Abra o painel, confira se a letra está livre e confirme a identidade antes de autorizar de novo. Não crie outro perfil por cima de uma fila pendente. |
| Envio comum interrompido | Preserve a origem. Restabeleça a rede, confira a mesma conta e o mesmo modo. Deixe o FraDrive terminar a fila e compare o destino pelo provedor. Se houver erro, mantenha o cache intacto. |
| Enviar ZIP interrompido | Confira a pasta exclusiva no Meu Drive. A retomada no byte exato não é garantida; pode ser necessário retransmitir integralmente. Verifique se o arquivo já existe e está íntegro antes de repetir. |
| Pouco espaço | Pause a entrada de novos arquivos. Feche editores e deixe os envios pendentes terminarem. Arquivos abertos ou pendentes podem exceder os limites de cache. |
| Falha no instalador | Preserve o perfil e a instalação. Verifique os pré-requisitos e tente reinstalar a mesma versão verificada depois de resolver a fila. Não substitua manualmente arquivos da pasta do aplicativo. |

Se houver arquivos locais sem confirmação, não apague o cache nem use limpeza. Com o aplicativo encerrado, preserve uma cópia privada de `%LOCALAPPDATA%\FraDrive2` e das sessões existentes em `%LOCALAPPDATA%\FraDrive2Dev\Sessions`. Não compartilhe esses dados. O cache pode conter conteúdo em claro. Sessões protegidas pelo Windows podem depender do perfil original. Uma cópia local não garante recuperação em outro computador.

A limpeza remove dados locais do perfil. Para retirar uma autorização remota, revise também o acesso no provedor.

[WinFsp - Windows File System Proxy, Copyright (C) Bill Zissimopoulos](https://github.com/winfsp/winfsp)
