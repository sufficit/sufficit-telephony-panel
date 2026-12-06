# Agrupamento dos troncos PJSIP Flux e TIP

O cartão FLUX passou a agrupar a entrada `PJSIP/xep-cd2e8582c6f1f111a256f26e44c3a574`.
O cartão TIP passou a agrupar a saída `PJSIP/xep-8f528b18e42ef111aa58f26e44c3a574`.
Os dois endpoints já haviam sido observados no inventário central. A regra DATORA
já incluía o endpoint compartilhado `PJSIP/xep-d64e8b18e42ef111aa58f26e44c3a574`.
O endpoint individual observado anteriormente foi aposentado no Asterisk.

A suíte passou em 1.796 verificações, incluindo a classificação dos canais com
sufixo de chamada. O verificador aceitou o catálogo e o arquivo de produção.
A revisão `01a24dc5fbdf74c3b8aca72780e3f87a` foi aplicada no Eveo Apps com
reinício do serviço do painel. `/health` e `/board` responderam com HTTP 200.
O backup está em `eveo-apps:/var/backups/panel-troncos-pjsip-20261206T235230Z-arslwsh9/`.

Os dois endpoints GTGI já estavam contemplados pela regra de produção e seguem
aguardando observação no inventário central do painel. A verificação de produção
usou o inventário e as regras do serviço. A aba autenticada ficou sem teste visual.
