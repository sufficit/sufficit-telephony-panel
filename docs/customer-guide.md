# Painel de telefonia — guia do cliente

O painel de telefonia (`https://panel.sufficit.com.br`) mostra, em tempo real, os
ramais, filas, números de entrada e chamadas da sua empresa. Ele serve para
**acompanhar ao vivo**; o histórico, as gravações e as tags ficam no Blazor —
veja o [guia do histórico de chamadas](https://github.com/sufficit/sufficit-blazor/blob/main/docs/USAGE-CALL-HISTORY.md).

## Acesso

- Entre com o seu usuário Sufficit. Se tiver acesso a uma só empresa, ela abre
  automaticamente; com várias, escolha no filtro.
- Ver o painel exige a permissão `telephony.panel` da empresa.
- Ouvir e sussurrar exigem, além dela, `telephony.monitor` e um **ramal
  preferencial** cadastrado para o seu usuário (é nele que o áudio toca).
- Peça essas permissões ao administrador da conta ou ao suporte Sufficit.

## O que aparece

- **Ramais**: registrado, livre, chamando ou em ligação, incluindo ramais de
  agentes de voz com inteligência artificial.
- **Filas**: chamadas aguardando e em atendimento.
- **Números de entrada (DID)**: ligações recebidas no momento.
- **Chamadas**: cada ligação ativa, com origem, destino e duração.

A falta de um evento no painel não prova que um ramal está desligado; confirme no
histórico ou com o suporte.

## Ouvir e sussurrar

1. Abra o menu do cartão (clique direito, botão de ações ou Shift+F10).
2. Escolha **Ouvir** ou **Sussurrar**.
3. O sistema **liga para o seu ramal preferencial**; o áudio não sai no navegador.
   Atenda esse telefone.
   - **Ouvir**: você escuta a conversa e ninguém escuta você.
   - **Sussurrar**: você fala com o lado escolhido (por exemplo, o agente,
     humano ou de IA) sem que o outro lado ouça. Escolha a perna do agente quando
     quiser orientá-lo.
4. Para encerrar, desligue o seu telefone. Fechar a janela do navegador não encerra
   a escuta. Uma sessão dura no máximo 30 minutos; a tecla `*` passa para a
   próxima chamada no modo contínuo.

## Dúvidas frequentes

- **A chamada terminou; onde ouço a gravação?** No histórico do Blazor, até
  cerca de 5 minutos após o término.
- **Por quanto tempo as gravações ficam guardadas?** Um ano.
- **O agente de IA aparece no painel?** Sim, pelo ramal dele, como qualquer ramal.

Detalhes técnicos: [supervisão](board-supervision.md) e [acesso do cliente](customer-access.md).
