# Número amigável no cartão de ramal

A mesa de operação exibe o número amigável antes da descrição, no formato `6200 · Guiachat`. O número é derivado de uma chave numérica cadastrada e segue a apresentação do portal. O título preserva zeros à esquerda e evita prefixos duplicados. Uma chave GUID ou um padrão de filtro não gera número amigável. O identificador SIP completo permanece nos detalhes do cartão.

O commit `6b14068` passou em 1.790 verificações. Os testes cobrem SIP e PJSIP, prefixo existente, cartão sem observação, GUID, regex e outros tipos de recurso.

A release `friendly-number-20261206-6b14068` entrou em produção no eveo-apps às 09h29 de Brasília. A transferência foi comparada por checksum e a configuração coincidiu com a release anterior, `signalr-10-0-15-7268a33`. O helper passou o health interno e a checagem pública retornou `running`; a API de frota anônima retornou HTTP 401. A nova apresentação não foi aberta em uma sessão autenticada de produção durante o deploy.
