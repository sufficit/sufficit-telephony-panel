# Carregamento das filas na mesa

Objetivo: distinguir consulta inicial, consulta indisponível e vazio confirmado ao carregar a mesa ou trocar de cliente.

Referências: os dois prints fixam a seção atual. O DESIGN.md mantém os tokens da mesa e a Sufficit.Blazor.UI fornece o skeleton. O indicador fica dentro da seção de filas, com texto de status acessível e sem contagem durante a consulta. A atualização periódica mantém a leitura já exibida enquanto aguarda o novo resultado.

- [concluído] Reproduzir a renderização prematura no teste da seção de filas.
- [concluído] Ligar o placeholder à seleção ativa e validar carregamento, vazio, indisponibilidade e filas carregadas.
- [concluído] Validar a suíte e o navegador, enviar a main, publicar somente o painel no eveo-apps e registrar as evidências.

## Validação

O teste de navegador reproduziu na versão anterior a montagem inicial com
`0 / 0` e a mensagem de lista vazia. Com a correção, o primeiro quadro exibe
“Carregando filas…” e um travessão no total. O teste também confirmou a transição
para filas carregadas, vazio confirmado e indisponibilidade. As suites
`queue-summary.browser.cjs` e `queue-board.browser.cjs` passaram. O visual do
placeholder foi verificado em desktop e celular com o navegador em Development.
A suíte .NET passou nas 1.793 verificações.

A versão `queue-loading-20261206-45d9c53` foi ativada no eveo-apps. Os 252
arquivos transferidos foram conferidos por SHA-256 e o appsettings.json
coincide com o da versão anterior. SHA-256 do assembly ativo:
`445f5dbab448a25521a0b6c68517b5a9af401056907ee7fe17b2c9c23a92b9ac`.
O health do socket e o público passaram. A API de frota anônima retornou 401.
A verificação visual foi local, usando dados de demonstração. A versão de
rollback é `friendly-number-20261206-6b14068`.
