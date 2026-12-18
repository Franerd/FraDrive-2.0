# Motor de envio protegido

Fork mínimo e opcional do [rclone v1.76.1](https://github.com/rclone/rclone/tree/90b51bb9bccc1df9ab0edb9524b30345315ab00b), usado pelo FraDrive .24 para cópias novas pelo Explorador. Código sujeito à licença GPLv3 do projeto; manter a licença do rclone e as fontes correspondentes ao distribuir um binário derivado.

## Arquivos

- protected.patch altera somente vfs/dir.go, vfs/file.go, vfs/write.go e vfs/vfscommon/options.go.
- fra_protected.go implementa identificação, diário, checksum e promoção.
- fra_protected_test.go cobre a proteção e registra local apenas nos testes focados.
- fra_protected_main.go registra os backends drive, onedrive, alias e local e os comandos cmount/rcd. Os demais provedores continuam usando o motor oficial.
- Build.ps1 exige o commit de origem limpo e Go 1.26.0 windows/amd64; aplica o patch, executa os testes de escrita/proteção e verifica o hash do executável.

O teste funcional externo que importa todos os backends é afastado apenas durante a suíte focada e restaurado no finally. Não se apresenta essa suíte como execução de todos os testes do rclone ou homologação de todos os provedores.

## Reprodução

Em checkout limpo do commit fixado, com Go 1.26.0 no PATH:

~~~powershell
.\Build.ps1 -Source C:\Lab\rclone -Destination C:\Lab\fdprotected.exe
~~~

SHA-256 esperado:

~~~text
D0B2051782B24B978A36A04AA029A3DE2EEC69B5AE353BEA10BF9D766C1F236D
~~~

Uma recompilação independente no laboratório, usando este script sobre checkout limpo, produziu o mesmo hash. O aplicativo também exige esse hash em EngineLease.

Para incluir o motor em uma preparação de laboratório, acrescente -ProtectedEngine C:\Lab\fdprotected.exe aos parâmetros usuais de App/StageLab.ps1. A opção do painel só fica disponível quando o motor estiver presente. A presença não dispensa a verificação de hash na montagem.

## Fila do OneDrive Personal

O aplicativo seleciona este motor também para a fila do OneDrive Personal. personal.patch e fra_stage.go registram um identificador aleatório em FraPending antes da primeira requisição de upload de um arquivo novo em várias partes. O motor envia para FraDrive-<identificador>.partial na pasta de destino, consulta o servidor e compara tamanho e hash comum antes de renomear. Verifica novamente o objeto final. Uma nova tentativa usa a mesma identidade persistida na fila. A ausência de hash, a colisão com outro destino e um resultado incerto mantêm a operação pendente para nova verificação. Preservar a fila e seus metadados na recuperação.

O caminho existente de atualização de objetos já conhecidos continua separado. A opção de envio direto do Google não é necessária. Ver [ensaios de interrupção](../../QA24One/MULTIPARTES.md).

## Contrato do envio direto

FraProtect e FraJournalDir são opções internas de vfsOpt no controle local. FraJournalDir deve ser absoluto. A proteção requer MD5 e Move no servidor; não usa fallback para cópia ao nome final.

A rota aceita cópias novas com blocos adiantados em uma janela de 16 MiB e até 128 entradas por arquivo. O motor copia os blocos para memória e só contabiliza o prefixo contínuo. Lacunas ao fechar, sobreposição e retrocesso impedem a confirmação. O diário pode repetir a troca atômica por até 127 ms de espera acumulada. Não substitui objetos existentes. Tamanho positivo precisa ser informado antes dos bytes; EOF zero, ausência de tamanho, excesso de bytes ou seek inválido não qualificam conclusão. Renomeações e edição devem usar a fila normal. A configuração padrão do aplicativo continua sendo a fila, e o envio direto sem essa proteção continua bloqueado.

| Estado do diário | Significado |
|---|---|
| writing | Bytes recebidos localmente; persistência remota ainda não demonstrada |
| confirming | Fechamento com tamanho esperado; conferência do objeto provisório |
| promoting | Tamanho e MD5 do provisório conferidos; renomeação em andamento |
| confirmed | Nome final consultado e conferido; confirmação persistida |
| failed | Escrita ou conferência falhou; conservar a origem |
| uncertain | Resultado da promoção precisa de reconciliação; não repetir automaticamente |

O processo proprietário e o instante do checkpoint ajudam a distinguir escrita ativa de registro abandonado por queda. O diário não contém os bytes do arquivo. Depois de interrupção, a recuperação testada foi um reenvio integral explícito da origem, sem sobrescrever um final já existente.

Os limites, a metodologia dos cortes e os resultados Google estão em [RESULTADOS.md](../RESULTADOS.md). A política de ciclo de vida dos diários e a qualificação do pacote final continuam abertas.

Gate 8 (18/12/2026): Build.ps1 aplica por padrao o patch de objeto VFS recuperado do Gate 7, inclui teste de substituicao e verifica SHA-256 BFD8F3F44694858D95EE8574721479F38B7D5F69C174F7737A8E5EC6C0B4BE15. O hash historico acima permanece reproduzivel com -Legacy.
