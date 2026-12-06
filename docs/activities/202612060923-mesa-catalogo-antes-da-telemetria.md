# Mesa do cliente baseada no catálogo

- A seleção carrega o catálogo autorizado e monta a mesa antes da conexão de observação. Se a coleta falhar, a mesa mantém os recursos cadastrados após verificar novamente o acesso ao cliente e descarta o estado ao vivo anterior.
- Cartões de ramal sem observação mostram a identidade numérica SIP ou PJSIP presente nas chaves exatas do catálogo. O estado de registro e alcance continua desconhecido sem evidência operacional.
- O cliente investigado tem apenas o Guiachat no catálogo. O Asterisk do Google conhece seu registro chan_sip, mas a consulta às views de registro SIP da base compartilhada não retornou esse contato. O catálogo não inventa o registro nem outros ramais.
- O teste reproduziu a ausência do identificador configurado antes da correção. Após o ajuste, `dotnet run --project tests/Panel.Tests.csproj` passou com 1.782 verificações e o aviso existente NU1903 em Microsoft.AspNetCore.SignalR.Common 10.0.11.
