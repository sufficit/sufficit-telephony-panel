# Mesa do cliente baseada no catálogo

- A seleção carrega o catálogo autorizado e monta a mesa antes da conexão de observação. Se a coleta falhar, a mesa mantém os recursos cadastrados após verificar novamente o acesso ao cliente e descarta o estado ao vivo anterior.
- Cartões de ramal sem observação mostram a identidade numérica SIP ou PJSIP presente nas chaves exatas do catálogo. O estado de registro e alcance continua desconhecido sem evidência operacional.
- O cliente investigado tem apenas o Guiachat no catálogo. O Asterisk do Google conhece seu registro chan_sip, mas a consulta às views de registro SIP da base compartilhada não retornou esse contato. O catálogo não inventa o registro nem outros ramais.
- O teste reproduziu a ausência do identificador configurado antes da correção. Após o ajuste, `dotnet run --project tests/Panel.Tests.csproj` passou com 1.782 verificações e o aviso existente NU1903 em Microsoft.AspNetCore.SignalR.Common 10.0.11.

## Produção

- Em 06/12/2026 às 09h24 de Brasília, a release `catalogue-first-20261206-d6909cd` entrou em produção no eveo-apps. A anterior, `queue-announcement-96a2fe9`, permanece disponível para reversão.
- Artefato Release gerado do commit d6909cd; a verificação por checksum via rsync não mostrou diferenças. SHA-256 do assembly ativo: `ca2587311aa4a3d290e41cac78180d6d0828ee21dbd0ac5b882939a390e88693`. O arquivo appsettings.json era idêntico ao da release anterior.
- O helper de release, sob bloqueio, reiniciou somente o painel e confirmou o health pelo socket. O health público retornou `running`, a rota anônima de frota retornou HTTP 401 e a URL com o contexto informado respondeu HTTP 200. O journal não mostrou erros desde a ativação durante a verificação.
- A transição visual com sessão autenticada e perda real de telemetria em produção não foi exercitada. O teste de regressão do cartão e a suíte local passaram antes da publicação.
