# Mesa de operação

## Página dedicada e links compartilháveis

O domínio público agora abre sem prefixo: `https://panel.sufficit.com.br/`.
The dedicated board is `/board`; `/mesa` remains a compatibility redirect.
Only the mosaic is shown. Filters and display options open from the icon beside
the extension count. Details open in a popup; normal-page/settings links open
another tab. Fullscreen uses the board container, not the whole normal page.
On desktop, trunks and queues share available viewport height according to content:
short/empty trunks leave room for queues, with internal scrolling only when needed.
On mobile, sidebar lists follow natural height in the responsive document flow.

### Resizing sections

On screens wider than 900px, drag the divider between extensions and the sidebar
to change their widths; drag the divider between trunks and queues to change
their heights. Narrow visible grips highlight on hover/focus. Minimum sizes keep
each section accessible. The normal board and dedicated `/board` share this layout
preference; filters, selected contexts and authorization are unchanged.

The browser stores only `{ version: 1, columns, rows }` under
`telephony-panel-board-layout-v1` in localStorage. Values are proportions, not
fixed pixel dimensions. `rows: null` means automatic content-based sizing: short
trunk lists leave room for queues. Moving the horizontal divider selects a manual
height ratio. The preference survives reloads; it is local to this browser/origin,
not synchronized to other devices or users. No tenant data is stored there.

Focus a divider and use the corresponding arrow keys (2% steps; Shift: 10%).
Home/End select the size limits; Enter or double-click resets that divider.
Escape cancels an active drag. On narrower screens the existing stacked layout is
used and the desktop preference is retained. Malformed/blocked storage never
breaks the board: resizing still works for the current session.

Example: `/board?contextid=d21cfb049d37473b837c67591a26feed&q=6007&text=peers`.

- `contextid`: company UUID; omitted means the manager-authorized entire exchange.
  Generated links use the compact 32-character form. Legacy `company` is accepted
  on input and replaced with `contextid` without adding a history entry. If both
  are present, `contextid` wins; invalid/duplicate canonical values never fall back
  to a different legacy company. Clear removes both keys. URLs do not grant access.
- `q`: texto (máximo 100 caracteres), aplicado aos tipos escolhidos.
- `text`: combinação `peers,trunks,queues`; omitido afeta tudo. `none` não aplica
  texto a nenhum tipo. Um tipo desmarcado continua visível, sujeito aos outros filtros.
- `node`: servidor; omitido significa todos.
- `state`: online, offline, registered, unregistered, busy ou unknown; omitido=todos.
- `channels=true`: somente cartões com canais observados; omitido=desligado.
- `tab` e `page`: aba e página (base zero), omitidos na mesa/página inicial.

Controles atualizam a URL; recarregar, compartilhar e voltar/avançar restauram
preferências. Digitação substitui a entrada atual para não gerar histórico por
caractere. Trocar empresa ou reconectar preserva os demais filtros. Limpar filtros
remove também empresa, sem alterar regras ou inventário. URLs nunca concedem acesso:
autorização de gerente/empresa continua conferida no servidor. Texto pode conter
dados pessoais; compartilhar links apenas com pessoas autorizadas.

Retenção e regras são configurações compartilhadas, não filtros de URL. Permanecem
na área expansível “Recursos lembrados e limpeza” e em “Configurar mesa”.

A aba inicial usa o mosaico compacto solicitado: recursos à esquerda, troncos
conhecidos e filas à direita. As abas Ramais, Chamadas,
Canais e Filas permanecem disponíveis. O mosaico usa os mesmos dados autorizados
e a mesma conexão gRPC compartilhada, complementada pelos snapshots autorizados
de registro e de chamadas por DID na API, sem AMI no navegador.

## Leitura

Cada cartão pertence a um servidor. Verde indica evidência de registro ou alcance,
nunca disponibilidade garantida. Âmbar indica canais observados/uso; azul, toque;
vermelho, ausência de registro ou resposta; neutro, informação ausente. Os rótulos
explicitam a evidência, sem depender apenas de cor. O horário e as evidências
separadas de registro, alcance e uso estão no detalhe selecionável por teclado.

Um evento antigo continua sendo uma observação, não inventário reconciliado.
Mesmo canal Down não prova chamada encerrada. As restrições da projeção e da
[correlação de chamadas](call-channel-correlation.md) continuam aplicadas.

Na central geral, os eventos não fornecem classificação segura de tronco/ramal.
Use [Configurar mesa](board-configuration.md) para classificar explicitamente,
agrupar aliases e ocultar recursos. Ao filtrar empresa, os cartões autorizados do
portal continuam sendo a base; as regras de apresentação são aplicadas depois.
Não há inferência automática por prefixos nem fabricação de cadastro ausente.

Ao selecionar uma empresa, `GET /telephony/panel/cards?contextid=<guid>` traz
todos os ramais ativos no cadastro, inclusive os que nunca emitiram eventos.
A mesa renova o catálogo a cada minuto e mantém os filtros de exibição.
Cada ramal sem observação aparece com estado desconhecido e permite abrir
**Contatos PJSIP** conforme as permissões do operador.

A mesa combina os registros PJSIP e os eventos com o cadastro pelo GUID do ramal.
O número curto identifica o ramal apenas dentro da empresa. Os canais numéricos
legados de dez dígitos com prefixo `00` continuam vinculados ao mesmo ramal.
Um dispositivo visto em vários servidores ocupa um cartão. Telefone e WebRTC
mantêm cartões separados quando há evidência dos dois dispositivos.

Na visão central, canais técnicos como `Local/...;1` e `Local/...;2` não geram
cartões de ramal. Permanecem na aba Canais e na correlação das chamadas. Cartões
derivados de canais usam apenas identidades SIP/PJSIP/IAX2; o sufixo hexadecimal
da instância do canal é removido, sem truncar sufixos não hexadecimais do endpoint.
Isso não classifica automaticamente ramal versus tronco: as regras FOP continuam
responsáveis por essa distinção. Não há limpeza do inventário na atualização.

### Limite de contatos PJSIP

O selo âmbar com o ícone de dispositivos mostra **contatos ativos/limite** quando
o ramal atinge ou ultrapassa o limite e a substituição automática está desativada.
Telefone PJSIP e WebRTC compartilham o limite em todos os servidores. Se o selo
aparecer nos dois cartões, conte o ramal uma única vez.

Com `remove_existing=yes`, o Asterisk pode substituir um contato ao receber um
novo registro. A mesa mantém a cor de conexão e os detalhes dos contatos, mas
omite o selo. Exclua esses ramais da contagem de ramais no limite. O perfil
CGNAT ativa essa opção e define o limite em um contato. Para decidir se há
alerta, consulte `capacity.replacesExisting` na API.

| Ocupação | Substituição automática | Selo no cartão | Conta como ramal no limite? |
| --- | --- | --- | --- |
| 1/1 | Desativada | **1/1** | Sim |
| 1/1 | Ativada | Sem selo | Não |
| 4/5 | Desativada | Sem selo | Não |
| 5/5 | Desativada | **5/5** | Sim |
| 5/5 | Ativada | Sem selo | Não |

Os exemplos pressupõem dados válidos. Se a API omitir a capacidade ou a
contagem vencer, a mesa oculta o selo até receber dados atualizados.

### Presença nas carteiras

O painel atualiza os contatos PJSIP separadamente das consultas de chamadas e das
filas. A cada ciclo, consulta chamadas de entrada de até seis empresas da carteira,
priorizando as que têm chamada no fluxo. O aviso de cobertura parcial indica que
as contagens de chamadas podem estar incompletas. Uma falha ou demora nessa
consulta preserva os registros válidos dos ramais.

Para o SIP legado do Google, o coletor publica a cada cinco minutos uma leitura
privada separada em `/var/lib/sufficit-telephony-panel/migration/legacy-sip.json`.
O painel exige a mesma empresa e o mesmo GUID do ramal no cadastro autorizado,
descarta dados com mais de seis minutos e respeita eventos de baixa posteriores.
Um aparelho sem monitoramento de alcance pode estar registrado. A ausência de
evidência também pode significar que uma fonte está indisponível.

## Interação e limites

- [Manter recursos já vistos](retained-resources.md) vem ligado por padrão: guarda
  identidades sem congelar estados ou canais; limpeza explícita e confirmada.

- Empresa continua filtro opcional. Texto, nó e estado filtram o mosaico.
- **Só com canais observados** é um botão liga/desliga, inicialmente desligado,
  que substitui a antiga seção lateral duplicada. Filtra ramais, troncos e filas
  após as regras e junto dos demais filtros, antes da paginação. Usa canais
  presentes no snapshot e entradas observadas na fila, não apenas registro ou alcance.
  Não altera inventário, retenção, regras ou abas de diagnóstico. Desligar restaura
  os demais cartões. A preferência é preservada na URL, inclusive ao reconectar.
- Na página dedicada, Clique/Enter abre detalhes em um popup sobre o mosaico,
  sem acrescentar conteúdo abaixo nem sair da página. Nenhuma operação telefônica
  é disparada. Ouvir/Sussurrar mantém confirmação por canal.
- Paginação de 120 ramais, 40 troncos e 40 filas por página, com navegação independente.
- Em **Filtros → Representante**, o gerente pesquisa por nome ou identificador.
  O botão **Copiar link da carteira** gera `/board?representativeid=<guid>` sem
  filtros locais. Quem abre o link entra com sua própria conta. Um representante
  com uma concessão direta usa a carteira ativa expandida pelo serviço de telefonia.
  A consulta inclui a própria empresa e os representados diretos. Não há expansão
  recursiva nem concessão de supervisão pelo link.
- Os cartões da carteira exibem a empresa, inclusive sem atividade. A descoberta
  exige contexto comprovado e a visão da carteira não usa o inventário global.
- Na mesa e na aba **Ramais**, o código SIP de dez dígitos aparece junto do
  número curto quando há uma observação SIP autorizada. A busca aceita o
  código completo com os zeros iniciais. A tela não deduz o prefixo a partir
  do ramal curto, que pode se repetir em várias empresas.
- Grid com rolagem local, colunas adaptativas e duas colunas no celular; lateral
  abaixo da grade em telas estreitas. O detalhe mostra até 100 canais, com aviso.
- Estado derivado e agrupamento reutilizam o snapshot autorizado. Não existem
  comandos novos de transferência, discagem, encerramento ou disponibilidade do
  operador. A toolbar da imagem de referência não foi copiada como ações fictícias.

## Correlação de chamadas e atividade das filas

- Os cartões mostram um resumo por `node + Linkedid`; os canais técnicos da mesma
  chamada ficam nos detalhes, sem gerar linhas de chamada duplicadas. Sem Linkedid,
  o canal continua explicitamente sem correlação. Não se juntam servidores por número.
- O contrato de fila do cadastro (`^Local/<extensão>`) é compatibilizado com o
  identificador nativo dos eventos QueueCaller. Isso não altera o plano de discagem.
- QueueCallerJoin indica espera; AgentConnect mantém a associação durante o
  atendimento; AgentComplete/abandono/desligamento removem a atividade. QueueCallerLeave
  remove a espera, mas não apaga um AgentConnect recebido antes dele.
- Campos vazios ou `<unknown>` não substituem origem, destino ou Linkedid conhecidos.
  NewConnectedLine atualiza o destino. O nome autorizado da fila aparece no resumo
  quando existe associação ativa com ela.
- Quando um evento de fila omite AccountCode, somente o canal exato no mesmo nó
  pode fornecer essa evidência. O filtro de contexto continua obrigatório para
  expor chamadas de um cliente. Canais internos relacionados também precisam do
  AccountCode do cliente; o nome da fila não concede acesso.
- Retenção de cartões não retém chamadas antigas. Ausência de eventos continua
  sendo estado desconhecido, não prova de fila vazia. A coleta não reconstrói chamadas
  encerradas antes da conexão ou perdidas em uma lacuna do observador.

## Testes visuais e de fluxo

`tests/operator-board.browser.cjs` usa a fixture Development na porta local 5169,
com Playwright existente através de NODE_PATH. A fixture possui 72 cartões extras
apenas no mosaico para testar densidade; não modifica contagens da fixture de
chamadas/canais e jamais é ativada por query string em Production.

Capturas em `.impeccable/review/board-*.png`: claro 1440px e 1977px (largura da
referência), escuro 1440px, móvel 390px. São dados fictícios explicitamente
identificados; não comprovam fluxo autenticado nem inventário real.

## Contagem global das filas ARI

A visão com direito global lê `GET /api/queue/nodes/{nodeId:N}/snapshot` de cada
fonte `AnyContext`: uma requisição por nó, compartilhada entre sessões com cache
de dois segundos, até quatro consultas simultâneas e orçamento total de cinco
segundos. O agregado suporta até 1.000 contextos por nó e 4 MiB. Fontes sem
`AnyContext` continuam limitadas aos contextos fixos. Empresa selecionada e
carteira de representante usam somente seus contextos autorizados; nunca consultam
o agregado global. A autorização é revalidada depois da leitura.

Filas comerciais migradas para ARI não produzem os eventos `QueueCaller*` do
Asterisk. Recursos lembrados também não comprovam estado atual. Por isso, os
contextos fixos de laboratório e os cartões históricos não substituem o snapshot
global dos controladores. O total de espera usa `pending` atual e autoritativo,
mesmo se a lista de visitas vier truncada; visitas já atendidas não contam como
espera. Na ausência desse total, usa apenas visitas observadas ainda não atendidas.
Chamadas nos troncos incluem atendimentos e outras etapas e não implicam espera.

Uma falha do agregado mantém somente nomes conhecidos com atividade indisponível;
401/403 descartam o snapshot em cache. O alerta de fontes informa a falha, inclusive
404 em controlador antigo. Preservar o inventário lembrado, sem recriar estado
atual a partir dele. O painel pode ser instalado antes dos controladores: se a rota agregada inicial
retornar 403/404, preserva os snapshots dos contextos fixos e mostra aviso de cobertura
global incompleta. A cobertura global exige um endpoint agregado disponível,
por atualização dos controladores/fachada ou configuração de `GlobalBaseUrl`
quando o controlador já o fornece. Commit e testes locais não comprovam publicação
nem aceitação em produção.

## Identificação e gestão nos detalhes da fila

Ao clicar em uma fila, os detalhes mostram o GUID completo da fila e da empresa,
com botão para editar exatamente esse cadastro no Blazor em nova aba. O endereço
usa `Panel:BlazorBaseAddress` (padrão `https://blazor.sufficit.com.br`) e a rota
`/pages/telephony/queue/edit?contextid={N}&queueid={N}`. A autorização para gestão
continua sendo aplicada pelo Blazor; visualizar a fila no painel não concede edição.

A identidade vem dos metadados do controlador ou da chave canônica
`queue:{empresa}:{fila}`, também preservada para filas nativas lembradas.
Cartão legado numérico sem GUID/contexto comprovados mostra a limitação e um botão
para a lista de gestão, sem inventar vínculo por nome ou número. Identidades
conflitantes também não geram destino de edição. Os detalhes de filas não mostram
registro SIP, alcance de ramal nem IP/aparelho; canais e supervisão permanecem.

Atualização operacional de 12/11/2026: painel liberado pelo mantenedor para
publicação a qualquer momento; cuidado de horário reservado ao servidor Google.
A release `queue-details-20261112-cd7141e` publicou os detalhes de GUID/gestão e a
compatibilidade 403/404 somente no eveo-apps, sem alterar controladores. Evidências
em [publicação do painel](activities/202611121254-publish-panel-queue-details.md).

## Resolução dos cartões numéricos antigos

Ao abrir uma fila sem GUID, o painel consulta a API central com o token do usuário
em `GET telephony/panel/queue-identity?extension={numero}&contextid={opcional}`.
A consulta usa o identificador exato do cartão, preservando zeros; não usa título
nem regex genérica. A resposta é conferida por número e escopo e a autorização é
revalidada. O resultado vale para o detalhe aberto; não há busca por cartão a
cada refresh. Trocar/fechar o detalhe cancela a solicitação. Erros têm nova tentativa,
resultado ambíguo orienta selecionar empresa e ausência não inventa identidade.

A API cruza vínculos numéricos preservados da migração com GUID/empresa presentes
no cadastro nativo atual; não reativa suff_queue, não concede SQL ao monitoramento
e não depende de alterar os controladores Google/ARI. A gestão continua aplicando
sua própria autorização. Vínculo removido do catálogo nativo não gera edição.

## Contagem e cobertura das filas

O cabeçalho mostra chamadas em espera / filas distintas com dados atuais. Filas
nativas são identificadas por empresa e GUID, somando uma fila mesmo quando
observada em mais de um servidor. Cartões sem identidade comprovada permanecem
separados. Cartões históricos ou com estado indisponível não entram nessa
contagem. Na visão global do gerente, filas são ordenadas pela utilização atual
(chamadas ainda aguardando), maior primeiro; empate prioriza estado atual,
nome e identidade. A visão por empresa mantém atividade/estado atual/nome.
Avisos explicativos e contagem histórica não ocupam o corpo do card.

Se alguma fonte estiver indisponível, desatualizada ou sem cobertura, o total
em espera aparece como mínimo parcial (`≥ N`), somando só as filas com dados
atuais; o motivo fica no tooltip do total e no diagnóstico das opções/alertas
externos. Sem nenhuma fila atual, aparece `—`. Zero sem `≥` só aparece com
cobertura completa das fontes configuradas. O histórico permanece disponível nos filtros
e detalhes; a mudança não remove filas nem modifica os controladores.

## Cartão único por fila

Após autorização e filtro explícito de servidor, o quadro reúne a mesma empresa
e GUID em um cartão. Chamadas e canais de todos os nós aparecem juntos; o cartão
mostra a soma das chamadas ainda aguardando nos snapshots atuais, uma vez por nó.
Réplicas históricas não criam outro cartão. Estados antigos não entram na soma;
uma fila parcialmente observada indica dados parciais, além do aviso global.

A seleção usa identidade estável de empresa/GUID, preservando detalhes e link de
gestão. Os cartões de fila não exibem o servidor. Os canais mantêm nó e
identificador original para supervisão; prefixos protegidos continuam associados
aos nós originais e exigem as mesmas validações no servidor. Busca e filtros
de atividade atuam na fila reunida. Ramais/troncos e inventário persistido não
mudam. Agrupamento em memória reutiliza o resultado enquanto dados/nó não mudam.

Um nome ou número antigo, sem GUID/empresa comprovados, não autoriza unir filas
de clientes diferentes. Esses registros permanecem separados até identificação;
a resolução ao abrir detalhes continua sem disparar consultas por todos os cartões.

## Fonte global separada da fachada de registro

Uma fonte `AnyContext` pode definir `GlobalBaseUrl` e `GlobalKeyFile` juntos,
somente em configuração administrativa. O agregado `/api/queue/nodes/{node}/snapshot`
usa esse par; snapshots por empresa e diagnósticos mantêm `BaseUrl`/`KeyFile`.
Ambos os endereços obedecem à mesma restrição de IP privado e credenciais locais
protegidas. A ausência do par mantém o comportamento anterior. Escopo, cache,
limites, validação e autorização não mudam.

Desde 13/12/2026, o painel usa EVEO (1), Apoint (2) e EVEO Alpha (3).
A fonte do Google foi retirada. O arquivo `deploy/90-google-global-queue.conf`
elimina do ambiente da aplicação as variáveis antigas do índice 0. Manter esse
índice reservado enquanto houver configurações legadas. A porta 18190 do Google
foi desativada. A consulta de presença PJSIP via API continua independente.

Em 13/11/2026, a leitura pelo usuário do serviço, com a DLL instalada e configuração
efetiva, confirmou cobertura válida de todos os três nós: Google464 contextos e
1.161 filas; E/A463 contextos e1.159 filas cada. Na verificação pós-ativação havia
4 chamadas em espera e5 em atendimento, com8 filas ativas nas primeiras40. Esses
valores são uma observação daquele instante, não constantes do produto.

## Atendimento encerra a participação na fila

Na apresentação do quadro, fila contém somente quem ainda não foi atendido por
um ramal. Saudação, anúncio, espera e chamada do atendente continuam na fila;
`connected`/`answered` deixam de aparecer nos fluxos, canais de detalhes e atividade
do cartão da fila. O cabeçalho e a ordenação global contam somente espera.
A chamada atendida continua nos ramais/troncos conforme seus canais autorizados.
Uma fila configurada pode permanecer visível vazia, sem a chamada atendida.

Os snapshots e o histórico do controlador preservam a contagem original de
atendimentos para os demais diagnósticos. O filtro ocorre na apresentação e
não encerra chamadas, altera roteamento ou muda a autorização. É o atendimento
do ramal, não o estado `Up` do canal do chamador, que remove a chamada da fila.


### Toque no destino e estado da origem

Uma origem PJSIP pode continuar com estado de canal Ring enquanto o destino SIP
já está Ringing. A origem apresenta **Destino tocando** e o destino **Tocando**
quando há correlação autorizada por linkedid no mesmo nó, sem contas conflitantes.
O estado AMI original permanece disponível no detalhe. Sem evidência correlacionada,
a origem mantém Discando. Canais Local não confirmam toque de endpoint; uma origem
Up não volta a animar por causa de outra perna em Ringing. Efeitos continuam
restritos às extensões; troncos/filas permanecem estáticos.


### Falha breve de discagem

O card da extensão exibe por dez segundos o motivo explícito reportado no Hangup:
número inexistente (causa 1), sem rota (2/3), prefixo inválido (5) ou formato
inválido (28). Ocupado, ausência de resposta, cancelamento e encerramento normal
não viram “número inválido”. Trata-se de resultado transitório em memória, sem
canal ativo, sem histórico persistido e sem animação de toque. Nova tentativa
limpa o aviso. Sem causa reportada pelo PBX, não há resultado inferido.

O PBX também pode encerrar imediatamente uma tentativa PJSIP com causa16
(normal), mesmo quando o usuário relata discagem inválida. Se Ring/4 termina
em até2s sem nenhum Up observado, o card apresenta **Tentativa encerrada**, em
âmbar e por dez segundos. Não é diagnóstico de número inválido. Uma chamada
atendida, estado desconhecido/Down ou cancelamento após toque prolongado não
usa esse aviso.

O aviso inclui o destino originalmente observado no exten do canal e a causa
numérica do Hangup (por exemplo,16 · Encerramento normal). Isso não é uma
resposta SIP. O AMI usado aqui não fornece status SIP, que não é inventado ou
convertido da causa. Ausências aparecem como Não informado. O exten original
é preservado apesar de mudança de connected-line/rota, sem formatar zeros ou
caracteres de discagem. Esses dados só acompanham o resultado transitório em
memória, com a mesma autorização e expiração; não vão para histórico de inventário.

### Não perturbe provável

Telefones e softphones com **Não perturbe** ligado recusam as chamadas com
"ocupado" (no MicroSIP, `486` com `Reason: Do Not Disturb`). A AMI informa apenas
a causa **17**. Quando uma tentativa para o ramal termina com causa 17 em até
3 s, sem ter tocado e sem nenhuma outra chamada do mesmo ramal naquele nó, o
card do ramal passa para **Não perturbe provável · n recusas**, sem aumentar o
tamanho do card nem trocar o fundo, que continua mostrando o estado do ramal
(registrado, já visto etc.), para não parecer offline: borda vermelha fina, ícone
de "não perturbe" no lugar do ponto e a tag **DND** na linha do título. A dica do card traz a quantidade de recusas, o
horário da última e a orientação de verificar o Não perturbe no telefone ou
aplicativo.

É evidência de recusa estando livre, não leitura da configuração do aparelho.
Ocupado durante outra chamada do ramal, recusa depois de tocar, causa diferente
de 17 e pernas `Local` não geram o aviso. O aviso dura 15 minutos desde a última
recusa (filas renovam a evidência a cada tentativa) e some assim que o ramal
volta a tocar no mesmo nó. Uma chamada ativa no card tem precedência. O registro
segue a mesma posse por `accountcode` das falhas de discagem e não guarda
chamador nem linkedid.

Motivo: clientes ativam o Não perturbe sem perceber e abrem suporte porque
"a fila não toca". Em 23/11/2026, no google-voip, os ramais de uma fila
recusaram cerca de 68 mil ofertas num dia por esse motivo.

#### Não perturbe confirmado × provável

- **DND** (tag vermelha cheia, "Não perturbe ativo"): confirmado pelo PABX, pelo
  estado de dispositivo legado `Custom:DND<ramal>` que os códigos `*76/*78` do FreePBX (em aposentadoria)
  mantêm (`BUSY`/`INUSE` = ligado; `NOT_INUSE` desliga). Fica até o PABX informar
  que desligou. O PABX só envia o evento quando o estado muda: um DND ligado
  antes da conexão do coletor só aparece na próxima mudança.
- **DND?** (tag com contorno, "Não perturbe provável · n recusas"): inferido das
  recusas com ocupado estando livre, como descrito acima.

Outras fontes de confirmação, como o `Reason: ... Do Not Disturb` da resposta
486 em ramais PJSIP, devem marcar o mesmo estado `Custom:DND<ramal>` no dialplan,
sem mudança no painel. Ramais `chan_sip` não expõem esse cabeçalho.

#### Presença do ramal

A presença nativa do Asterisk (`CustomPresence:<GUID do ramal>`, gravada pela API
de presença da EndPoints, sem códigos de discagem) aparece no card que tem a
chave `PJSIP/<GUID>`, nunca pelo número. Sem chamada ativa, a linha de status mostra:

| Presença | Card |
|---|---|
| `dnd` | **DND** cheio, "Não perturbe ativo" |
| `away` subtipo `busy` | "Ocupado · nota" |
| `away` | "Ausente · nota" |
| `xa` | "Ausência prolongada · nota" |
| `unavailable` | "Indisponível" |
| `available`, `chat`, `not_set` | estado normal do card |

A nota é o texto livre de até 140 caracteres. O fundo continua mostrando o estado
do ramal. Preview: `?preview=true&presencepreview=dnd|busy|away|xa|unavailable`.

## Troncos por fornecedor e encerramento de canal

O quadro reúne troncos com o mesmo nome/fornecedor, ignorando diferenças de
espaçamento e caixa, após autorização e filtro explícito de servidor. Entradas
DID/WhatsApp do catálogo continuam separadas. Seleção é estável por fornecedor;
chaves, fluxos, chamadas e históricos conservam a origem. Canais iguais em nós
diferentes continuam distintos no total e nos detalhes. A escuta contínua oferece
escolha explícita de nó/prefixo, preservando os controles existentes.

Gerentes encontram “Encerrar um canal…” no menu de cartões com chamadas e
“Encerrar canal” na tabela comum dos detalhes de ramal, tronco, fila ou canais.
A confirmação identifica canal e servidor. Cancelar, fechar ou trocar de visão
descarta a intenção; abrir/atualizar nunca envia encerramento. O botão funciona
independentemente de ramal preferido ou do suporte à escuta de canais Local.

O painel relê permissão, conexão e identidade antes do POST central
`telephony/panel/channels/hangup`. A API exige gerente, nó administrativo
conhecido e nome exato; relê UNIQUEID no AMI antes de Hangup e audita o operador
da sessão. Permissão telephony.monitor não concede encerramento. Canal sem
identidade, terminado ou desconectado não permite ação. Aceitação não apaga o
canal antecipadamente: a atualização vem do evento real. Falha não provoca
repetição automática. Testes usam fixtures/transportes simulados, sem encerrar
chamadas reais.

## Contatos PJSIP do ramal

Abra o cartão do ramal e selecione **Contatos PJSIP**. A aba exige uma empresa e
um único ramal identificados pelo painel. Ao abrir a aba, clicar em **Atualizar**
ou concluir um descarte, o painel consulta `GET /Telephony/EndPoint/Contact`
com os identificadores da empresa e do ramal. A API lê os registros vigentes no banco
de todos os servidores, incluindo WebRTC. Cada linha representa um registro. Mesmo
IP e porta podem aparecer em várias linhas com identificadores SIP `line` diferentes.
O aparelho declara seu próprio nome e um registro vigente não garante que ele atenda.

O painel verifica o acesso à empresa. A API do ramal exige `telephonyclient` ou
permissão de gestão dos ramais para consultar os contatos. O campo `canDiscard`
habilita **Descartar** e **Descartar todos** para quem tem `telephony.dialplan.update` no
cliente e para gerentes internos. A ação envia as versões das linhas selecionadas
para `POST /Telephony/EndPoint/Contact/Discard`. A API verifica a permissão novamente,
valida o vínculo entre empresa e ramal e registra o operador e o total descartado.
Se um registro selecionado mudou ou expirou, a API recusa o lote inteiro e o painel
consulta a lista novamente. Novos registros ficam preservados. Os aparelhos podem
voltar a aparecer assim que se registrarem de novo.

## Chamadas recebidas por DID

A entrada DID mantém sua identidade de catálogo mesmo quando o fornecedor do canal tem uma regra global de tronco. A API confirma a empresa, NUMENTRADA, GUID da DID e identidade atual do canal. O lado recebedor comprova a propriedade pelo ramal exato do cadastro e sua conta configurada no PABX, mesmo quando herda a conta de cobrança do originador. O mesmo tronco compartilhado ou o número discado no destino não comprovam uma chamada recebida. Uma DID reúne os canais dos nós autorizados no mesmo cartão; cada chamada recebida conta uma vez por DID/Linkedid/nó, com uma única âncora. Os canais próprios comprovados continuam disponíveis nos ramais; chamadas sem DID não criam associação de entrada.

O Status privado por nó e o resultado por contexto usam cache de dois segundos. O painel atualiza em seu ciclo existente e rejeita snapshots com mais de oito segundos. Uma leitura completa sem chamada mostra “Sem chamadas recebidas”; uma fonte indisponível avisa que o total pode estar incompleto. Chamadas encerradas saem do próximo snapshot; não há histórico completo e chamadas muito breves entre consultas podem não aparecer.
