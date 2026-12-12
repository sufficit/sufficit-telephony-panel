# Painel do operador e navegação incorporada

**Concluído localmente em 11/12/2026.** Com as alterações sobre `2ddd29c`, passaram as 28 verificações de navegador e auxiliares. As nove falhas identificadas em `7a1229a` foram reproduzidas antes da correção.

| Grupo de testes | O que foi conferido |
|---|---|
| Inventário, filtros, idioma e cliente | A [prévia](../tests/board-preview.cjs) tem uma operadora, dois DIDs e uma entrada WhatsApp. Os testes conferem os nomes antes e depois dos filtros. A [regra de agrupamento](board-configuration.md) troca a operadora e preserva o catálogo. |
| Detalhes no celular | O diálogo nativo perde o papel acessível antes da remoção pelo Blazor. O teste aguarda a remoção do elemento, confirma o retorno do foco e reabre o cartão sem restaurar a confirmação. |
| Toque e atendimento | O padrão da simulação de destino SIP também correspondia à origem PJSIP. Com o início do padrão delimitado, cada ponta tem um cartão. A resposta encerra a indicação de toque. A contagem usa singular e plural em português e inglês. |
| [Supervisão](board-supervision.md) | Dos quatro canais simulados, dois permitem ouvir e sussurrar, inclusive o atendido há 20 minutos. Os canais Local e sem empresa identificada permanecem bloqueados para essas ações. Encerrar canal tem permissão independente. |
| [Contrato HTTP](../tests/autosignin-navigation.http.py) | Aprovado sem Identity disponível. A API de frota devolve `401` e `X-Frame-Options: DENY` sem redirecionamento nem cookie de autenticação. A exceção para Hermes fica restrita ao painel com contexto válido. |

- [x] Reproduzir as divergências em rede isolada com a prévia de desenvolvimento e dados sintéticos.
- [x] Executar os [testes do painel](../tests). Passaram 26 cenários Chromium, o contrato HTTP e o script de formato de tokens com três testes.
- [x] Compilar em Release e executar 1.812 verificações .NET. Não houve chamada real, alteração no ARI ou implantação.
