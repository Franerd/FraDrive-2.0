# FraDrive 2.0.0.21 · Componentes e recompilação

Este complemento acompanha o [piloto Windows x64](https://github.com/Franerd/FraDrive-2.0/releases/tag/v2.0.0.21-preview). Preserve os diretórios Avisos/ e Fontes/ do ZIP Windows. O código próprio segue a [GNU GPLv3](../LICENSE). Os componentes abaixo mantêm suas licenças.

## Motor oficial

O [rclone 1.76.1](https://github.com/rclone/rclone/tree/90b51bb9bccc1df9ab0edb9524b30345315ab00b) tem licença MIT. Consulte Avisos/rclone.txt e Avisos/Go.txt. O executável oficial do piloto foi produzido com Go 1.27.5. A compilação alternativa descrita abaixo permite trocar a biblioteca sddl e produz um binário diferente.

**O rclone.exe utiliza github.com/cloudsoda/sddl sob GNU LGPLv3.** O texto da LGPL está em Avisos/github.com_cloudsoda_sddl@v0.0.0-20250224235906-926454e91efc.txt e o da GPL em Avisos/GPL-3.0.txt. O ZIP correspondente em Fontes/ contém a biblioteca. Você pode modificá-la e recombiná-la com o motor, inclusive depurar suas modificações, conforme a [seção 4 da LGPLv3](https://www.gnu.org/licenses/lgpl-3.0.html).

As bibliotecas HashiCorp go-cleanhttp 0.5.2, go-retryablehttp 0.7.8, go-uuid 1.0.3 e golang-lru/v2 2.0.7 seguem a [MPL 2.0](https://www.mozilla.org/en-US/MPL/2.0/). Cada uma tem fonte em Fontes/github.com_hashicorp_*.zip e licença em Avisos/github.com_hashicorp_*.txt. Não há custo adicional para obter essas fontes.

### Recompor o motor com sddl modificado

No Windows x64, use Go 1.26.0 ou compatível, Git e uma pasta nova contendo Fontes/ do pacote. Em PowerShell, execute os comandos separadamente e pare se houver erro.

```powershell
git clone --branch v1.76.1 --depth 1 https://github.com/rclone/rclone.git rclone
if ((git -C rclone rev-parse HEAD) -ne '90b51bb9bccc1df9ab0edb9524b30345315ab00b') { throw 'Revisão inesperada' }
$mod = 'github.com_cloudsoda_sddl@v0.0.0-20250224235906-926454e91efc'
Expand-Archive -LiteralPath "Fontes\$mod.zip" -DestinationPath fontes-sddl
Move-Item 'fontes-sddl\github.com\cloudsoda\sddl@v0.0.0-20250224235906-926454e91efc' sddl
# Faça as modificações desejadas em sddl antes de continuar.
Set-Location rclone
$env:CGO_ENABLED = '0'
go mod edit '-replace=github.com/cloudsoda/sddl=../sddl'
go build -mod=readonly -trimpath -buildvcs=false -tags cmount -o ../rclone-local.exe .
go version -m ../rclone-local.exe
..\rclone-local.exe version
```

O motor recompilado pode ser executado em separado. Para integrá-lo a uma compilação própria, calcule o SHA-256 do executável revisado com Get-FileHash. Na sua cópia das fontes, atualize a constante WindowsX64Hash em Core/EngineChecks.cs e as entradas de rclone.exe em App/StageLab.ps1 e Installer/Pack.ps1. Recompile, prepare e teste o pacote com esse arquivo. Mantenha as verificações de integridade e identifique a compilação modificada.

## Variantes do FraDrive

A variante de leitura do Google usa a adaptação de nomes em [GoogleLab/Engine](../GoogleLab/Engine). Os motores TeraBox usam o mesmo patch de VFS, o [backend comunitário](https://github.com/mill-master/rclone-terabox/tree/38482fe6bdabae350c627a43d3a4f57691bfb725) e dois pontos de entrada adaptados de rclone.go em [Tera](../GoogleLab/Engine/Tera). Os arquivos de entrada selecionam os comandos e provedores. A cópia de leitura usa teraread.go e a de escrita usa teraqa.go. Consulte as licenças MIT do rclone e do conector nesses diretórios.

Na raiz do repositório atual do FraDrive, com Go 1.26.0, Python 3.10 ou posterior e Git, use dois diretórios novos. O procedimento altera o checkout de trabalho do rclone. Execute somente numa cópia descartável.

```powershell
git clone --branch v1.76.1 --depth 1 https://github.com/rclone/rclone.git ../motor-lab
git clone https://github.com/mill-master/rclone-terabox.git ../tera-lab
git -C ../tera-lab checkout --detach 38482fe6bdabae350c627a43d3a4f57691bfb725
python GoogleLab/Engine/Tera/build.py ../motor-lab ../tera-lab
```

O script aplica o patch, testa e verifica fdnames.exe, confere seis fontes do backend e gera tera.exe e TeraMotor.exe com -trimpath. Os binários de 2.0.0.21 foram compilados sem -trimpath, com CGO_ENABLED=0 e go build -tags cmount seguido do ponto de entrada. Os hashes históricos dependem dos caminhos da máquina. Para usar as variantes recompiladas em pacote próprio, revise e atualize os hashes de ambos em App/EngineLease.cs, App/StageLab.ps1 e Installer/Pack.ps1 antes de recompilar.

## Instalação e avisos

O projeto usa o [Inno Setup](https://jrsoftware.org/). A [licença da versão 6.7.4](Inno-Setup-6.7.4.txt) corresponde à ferramenta documentada na bancada. Preserve créditos e endereços originais. O WinFsp e o .NET Desktop Runtime são pré-requisitos externos.

[WinFsp - Windows File System Proxy, Copyright (C) Bill Zissimopoulos](https://github.com/winfsp/winfsp)

## Aviso adicional de patentes

O arquivo [PATENTS.txt](PATENTS.txt) reproduz o mesmo texto encontrado nas fontes dos onze módulos abaixo. Os nomes e versões correspondem ao pacote 2.0.0.21.

- github.com/ProtonMail/go-crypto@v1.5.2
- golang.org/x/crypto@v0.58.0
- golang.org/x/exp@v0.0.0-20260813180055-c1d0aacb2297
- golang.org/x/image@v0.47.0
- golang.org/x/net@v0.62.0
- golang.org/x/sync@v0.24.0
- golang.org/x/sys@v0.49.0
- golang.org/x/term@v0.47.0
- golang.org/x/text@v0.43.0
- golang.org/x/time@v0.16.0
- google.golang.org/protobuf@v1.36.12
