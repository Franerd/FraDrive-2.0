# FraDrive 2.0 para Windows

[Política de Privacidade](https://fradrive.fracommander.uk/privacidade/) · [Termos de Uso](https://fradrive.fracommander.uk/termos/)

Monte suas contas de armazenamento em nuvem como unidades no Explorador de Arquivos.

[Site e download](https://fradrive.fracommander.uk/#instalar) · [Instalação, hashes e recuperação](RECUPERACAO.md) · [Software livre · GPLv3](LICENSE.md)

## Versão estável 2.0.0.24

Windows x64, .NET Desktop Runtime 10 x64 e WinFsp. Instalador sem assinatura Authenticode. Ao escolher Sair na bandeja, o FraDrive verifica se há uma versão estável mais recente no GitHub. A instalação automática exige um manifesto com assinatura Ed25519 válida e a conferência do SHA-256 do pacote. Para desativar, desmarque “Atualizar automaticamente ao sair” na bandeja. Confira o SHA-256 antes de instalar.

Escolha o modo de acesso antes de autorizar. A escrita pode modificar e excluir conteúdo existente na nuvem. A integração TeraBox por QR é experimental. O armazenamento protegido reduz o cache local quando o modo de envio permite, mas a fila recuperável continua necessária em determinados provedores e arquivos. MEGA oferece envio direto opcional até 4 GiB; a fila pelo Explorador permanece o padrão. TeraBox por QR continua experimental. Confira cotas e mantenha a origem até a confirmação.

## Software livre

O FraDrive é software livre sob a [GNU GPL versão 3](LICENSE). Você pode usar, estudar, modificar e redistribuir o programa, inclusive comercialmente, observando a licença. O programa é fornecido sem garantia nos limites legais. Os componentes de terceiros mantêm suas respectivas licenças.

- [Código-fonte das versões](SOURCES.md)
- [Como compilar e testar](BUILD.md)
- [Instalador e fontes da 2.0.0.24](https://github.com/Franerd/FraDrive-2.0/releases/tag/v2.0.0.24)

A raiz acompanha o desenvolvimento e já inclui os créditos do WinFsp na interface. Para obter a fonte exata de cada versão, baixe o anexo com sufixo `-source.zip`. Os arquivos automáticos das tags antigas correspondem ao site. Os pacotes Windows originais foram preservados com os mesmos hashes.

Não envie credenciais, sessões, arquivos pessoais ou logs sem revisão nas contribuições.

[WinFsp - Windows File System Proxy, Copyright (C) Bill Zissimopoulos](https://github.com/winfsp/winfsp)
