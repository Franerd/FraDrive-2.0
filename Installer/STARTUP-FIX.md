# Correção de inicialização automática (18/12/2026)

**Status:** fonte corrigida; aguardando homologação integral em VM e publicação de uma nova versão. A release estável v2.0.0.24 e seus checksums não foram substituídos.

## Causa e correção

- O instalador criava apenas o atalho do menu Iniciar. A entrada de logon anterior era controlada pela existência de credenciais de reconexão WebDAV/S3, não pelas unidades persistidas no catálogo (incluindo MEGA).
- O modo `--startup` também retornava antes de carregar o catálogo quando não havia essas credenciais.
- O instalador passa a criar um único atalho por usuário na pasta Inicializar, apontando para `current\FraDrive.exe --startup`. O caminho permanece válido em atualizações do executável. O desinstalador remove o atalho.
- Instalação e desinstalação removem somente a entrada legada Run/FraDrive2 cujo comando corresponde à instalação. Reconnect deixou de alterar o logon; credenciais e preferências locais continuam independentes do atalho.
- O modo de logon continua oculto na bandeja e mantém a proteção contra instâncias duplicadas. A montagem continua obedecendo às preferências e credenciais persistidas; nenhuma unidade é criada automaticamente sem configuração.

## Validação

- Build Release: 0 avisos, 0 erros; 190/190 testes .NET aprovados.
- Pacote QA reconstruído a partir do ZIP estável verificado, com executável corrigido; verificação de motores `--update-check` passou.
- Instalador QA compilado com Inno Setup 7.1.1. O compilador de distribuição anterior foi 6.7.4; repetir com a ferramenta de release antes de publicar.
- Segunda execução com `--startup` encerrou com código 0 sem alterar a instância existente.
- Pendente: teste de instalação/reinstalação/desinstalação com `Installer/QAStartup.ps1 -Installer <caminho>` exclusivamente em VM descartável; logon real após reinício e montagem de perfil MEGA já configurado. Não executar no PC de produção.
- Para instalações antigas sem atalho, é necessário executar o instalador corrigido; a troca de binários pelo atualizador antigo, sozinha, não cria o atalho.

Não publicar artefatos com o mesmo número da release anterior. Preparar a próxima versão e o manifesto autenticado após aprovação da homologação.

## Complemento 19/12/2026: persistencia Google Drive

A intencao de remontagem passa a ser gravada quando a unidade Google e montada com sucesso, nao somente no comando Sair. Retomada temporariamente malsucedida nao apaga os dados protegidos; desmontagem explicita e edicao de letra/modo cancelam a retomada. Build Release sem avisos/erros, 191/191 testes. Validacao em logon real e novo instalador ainda pendentes. A release 2.0.0.24 permanece imutavel.
## Pre-release 2.0.0.25
Hotfix de inicializacao e persistencia. Atualizacao in-place e execucao do atalho --startup testadas em dois PCs com Google Drive e MEGA; ambos remontaram sem nova autorizacao, em segundo plano e sem instancia duplicada. Reboot/logon real pendente. Distribuicao manual de pre-release; canal automatico e release Latest 2.0.0.24 inalterados.