# Compilar o FraDrive 2.0 no Windows x64

Use o arquivo FraDrive-2.0.0.N-source.zip da [versão desejada](https://github.com/Franerd/FraDrive-2.0/releases). Cada arquivo contém as fontes selecionadas da tag original do piloto, o inventário daquela versão e os termos atuais. As tags antigas da distribuição pública foram criadas para o site. Prefira o anexo com sufixo -source.zip aos arquivos automáticos dessas tags.

## Aplicativo e testes

Instale o SDK .NET indicado em global.json, o WinFsp x64 com winfsp-msil.dll para o laboratório e o Go indicado em Updater/go.mod. No PowerShell, na raiz das fontes, execute:

```powershell
.\verify.ps1
Push-Location Updater
go test ./...

Pop-Location
.\Installer\BuildUpdater.ps1 -Output .\FraDriveUpdate.exe
```

O script restaura dependências em modo bloqueado, compila em Release e executa os testes .NET. O teste Go do pacote Windows requer FD_TEST_PACKAGE apontando para a pasta de preparação App10b com os motores compactados. Para compilar só a interface, use `dotnet build App/FraDrive.csproj -c Release`.

## Motores e instalação

Execute em uma pasta de trabalho nova. Prepare os quatro motores externos nas versões usadas pelo piloto. Confira os hashes em App/StageLab.ps1 e Installer/Pack.ps1.

- rclone.exe vem do [rclone v1.76.1](https://github.com/rclone/rclone/tree/v1.76.1). O motor oficial usa cloudsoda/sddl sob LGPLv3 e componentes HashiCorp sob MPL 2.0. O ZIP Windows traz as fontes desses módulos em Fontes/ e os textos de licença em Avisos/.
- Para fdnames.exe, em um clone limpo do rclone na revisão indicada, execute `.\GoogleLab\Engine\Build.ps1 -Source C:\Lab\rclone` com Go 1.26.0. O script aplica names.patch.
- Para os conectores TeraBox, consulte a [revisão do projeto comunitário](https://github.com/mill-master/rclone-terabox/tree/38482fe6bdabae350c627a43d3a4f57691bfb725). Consulte as [instruções de recompilação e os avisos](Avisos14/README.md). As variantes portáteis de desenvolvimento têm hashes diferentes dos binários históricos.

Exemplo para 2.0.0.24, com o Inno Setup e os motores já preparados:

```powershell
.\App\StageLab.ps1 -Engine C:\Lab\fdnames.exe -OfficialEngine C:\Lab\rclone.exe -TeraEngine C:\Lab\tera.exe -TeraWriteEngine C:\Lab\TeraMotor.exe -Destination C:\Lab\Stage
.\Installer\Build.ps1 -Stage C:\Lab\Stage -Compiler "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" -Destination C:\Lab\Setup -Version 2.0.0.24
```

Ajuste o número para a versão escolhida. O instalador gerado localmente não tem promessa de identidade binária com o piloto. Em distribuições, inclua os termos GPLv3, as fontes correspondentes, os avisos e as fontes exigidas pelos componentes externos. Nunca inclua sessões, dados de usuários, credenciais ou chaves de assinatura.

## Verificação dos créditos na versão em desenvolvimento

Após compilar, execute `dotnet run --project QA/Credits14 -c Release`. O ensaio WPF mede o rodapé em quatro larguras e verifica o crédito e os links sem abrir o navegador. O teste e o rodapé foram acrescentados depois da 2.0.0.21.

O piloto foi verificado com [WinFsp 2.2.26323](https://github.com/winfsp/winfsp/releases/tag/v2.2). O instalador aceita o MSI oficial dessa versão se fornecido ao lado do instalador como winfsp.msi. O pacote de pré-lançamento não inclui o driver.

[WinFsp - Windows File System Proxy, Copyright (C) Bill Zissimopoulos](https://github.com/winfsp/winfsp)


## Atualizações estáveis

Installer/stable.pub contém apenas a chave pública Ed25519 do FraDrive. BuildUpdater.ps1 incorpora e verifica essa chave. Para uma distribuição independente altere a chave e o endereço de releases em Updater/channel.go. O certificado Authenticode do Windows é independente do manifesto assinado.

O pacote FraDrive-win-x64.zip de atualização contém apenas os arquivos de App10b na raiz. A versão e o hash do ZIP são assinados em manifest.json e manifest.json.sig. Mantenha a chave privada fora das fontes. A versão estável 2.0.0.24 usa a tag v2.0.0.24. Os pré-lançamentos anteriores exigem a instalação manual da versão estável. Atualizações do próprio atualizador ainda requerem o instalador completo.


## Pacote .24 (MEGA integrado)

Compile App e GoogleLab em Release conforme etapas anteriores. Gere motor MEGA sem tag framegaqa conforme QA24Mega/Engine/Build.ps1. Com seis motores da versão TeraBox validada e MEGA novo:

```powershell
.\Installer\Build24.ps1 -PreviousPacked C:\Lab\PreviousPacked -MegaEngine C:\Lab\MegaMotorIntegrated.exe -QueueEngine C:\Lab\fdqueue.exe -ProtectedEngine C:\Lab\fdprotected-recovered.exe -Destination C:\Lab\Packed24
```

Destino novo. Script empacota oito motores e limpa staging temporario. Confira hashes e FraDrive.exe --update-check antes de instalar; nunca distribua motor QA, dados de laboratorio ou cofre de sessao.
