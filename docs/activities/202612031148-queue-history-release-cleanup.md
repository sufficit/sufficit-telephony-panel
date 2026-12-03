# Histórico de filas e auditoria de anúncios

Em 2 de dezembro de 2026, o Monitor de Filas passou a exibir as tentativas de discagem e o ramal conectado na consulta paginada. Em **Consultar chamadas → Ver linha do tempo**, o operador também pode consultar a auditoria de anúncios dos últimos cinco dias. A consulta ocorre ao abrir o detalhe. Um evento de discagem representa uma tentativa. O evento de conexão identifica o ramal atendente. Uma tecla que pula o anúncio prevalece sobre o evento de conclusão emitido em seguida.

## Entrega e evidências

- Painel, commits `457f31f` e `96a2fe9`. O teste em navegador com dados de demonstração mostrou o intervalo de oito segundos entre a solicitação e a conclusão. Há cobertura de conclusão, salto por tecla e solicitação sem confirmação. A consulta direta aos registros reais de anúncios recebeu HTTP 401. A validação dessa parte com uma chamada real e sessão autenticada segue pendente.
- ARI, commits `03a9072`, `dbe3535` e `9e3753b`. A lista, o SLA e o turno correlacionam visitas dos controladores com eventos do servidor. Na verificação em produção no Google, os três concordaram sobre uma visita expirada e outra atendida. O relatório de turno identificou o mesmo ramal da linha do tempo.
- Em 3 de dezembro, o serviço do painel estava ativo no Eveo Apps com a release `queue-announcement-96a2fe9`. O endpoint público de saúde respondeu com status `running`.

## Consolidação e limpeza em 3 de dezembro

Os cinco commits de entrega já integravam a main remota dos respectivos repositórios. ARI, painel e dialplan tinham apenas o checkout principal registrado. A inspeção dos diretórios temporários locais não encontrou os pacotes, logs ou scripts de preparação identificados nesta entrega.

Em apoint-voip, eveo-voip e google-voip foram removidos os diretórios de preparação `/root/ari-queue-progress-0219`, `/root/ari-queue-progress-02110` e `/root/ari-queue-reports-02111`. Em cada nó, o estado do handover indicava 0.21.12 ativa e 0.21.11 disponível para reversão. Antes da remoção, a DLL de preparação da 0.21.11 foi comparada byte a byte com a cópia instalada. A ausência dos nove diretórios foi confirmada após a limpeza.
