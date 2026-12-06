# Placeholder de filas sem texto visível

Preservar o skeleton Sufficit.Blazor.UI, o travessão no total e o anúncio acessível. Usar a classe sr-only do painel para ocultar apenas o texto visual. O título do total não aparece enquanto carrega.

- [concluído] Ajustar a apresentação e verificar a regressão no navegador.
- [concluído] Validar a suíte, publicar no eveo-apps e registrar as evidências.

O navegador confirmou o placeholder e o travessão no total, com o anúncio
disponível a leitores de tela e visualmente oculto. A transição para os cartões
foi verificada em desktop e celular em Development. O teste de resumo de filas
e as 1.793 verificações .NET passaram.

Release `queue-placeholder-20261206-6d1ca44` ativa no eveo-apps. Foram
conferidos 252 arquivos e a igualdade do appsettings.json com a versão
anterior. Health do socket e público aprovados, frota anônima HTTP 401.
Rollback para `queue-loading-20261206-45d9c53`. A validação visual usou
dados de demonstração.
