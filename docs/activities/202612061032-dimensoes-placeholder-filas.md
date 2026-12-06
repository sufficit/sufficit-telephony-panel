# Dimensões do placeholder de filas na mesa

O print de referência mostra barras baixas no espaço destinado aos cartões. Reutilizar o skeleton de cartão da Sufficit.Blazor.UI e a geometria definida no CSS da mesa. Usar a altura de um cartão de fila sem chamadas como referência, pois chamadas e detalhes podem ampliar cartões reais.

- [concluído] Reproduzir a diferença no navegador e aplicar a geometria compartilhada no desktop e no celular.
- [concluído] Validar, enviar para main, publicar no eveo-apps e registrar as evidências.

O navegador reproduziu a altura anterior de 12 px diante de um cartão de 62 px.
Com a alteração, a mesa usa três placeholders que compartilham a geometria dos
cartões em repouso. O navegador aferiu 62 px no desktop e 68 px no celular para
ambos, além de largura útil e espaçamento das linhas. Os testes de navegador
de resumo e de cartões de fila passaram, assim como as 1.793 verificações .NET.
A validação visual usou dados de demonstração em desktop e celular.

Release `queue-card-placeholder-20261206-af1a134` ativa no eveo-apps. Os 252
arquivos transferidos passaram na conferência por SHA-256. O appsettings.json
coincide com o da release de rollback `queue-placeholder-20261206-6d1ca44`.
Health local e público responderam, o serviço está ativo e a API de frota
anônima retornou HTTP 401.
