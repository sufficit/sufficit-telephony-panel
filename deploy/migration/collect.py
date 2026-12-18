#!/usr/bin/env python3
"""Lê os registros dos PABXs e publica a comparação apenas na área privada do painel."""
import collections
import datetime as dt
import hashlib
import json
import os
from pathlib import Path
import re
import shlex
import subprocess
import uuid
import xml.etree.ElementTree as ET
import zipfile
from zoneinfo import ZoneInfo

BASE = Path("/var/lib/sufficit-panel-migration/reference.xlsx")
INVENTORY = Path("/mnt/sufficit/sufficit-servers")
TZ = ZoneInfo("America/Sao_Paulo")
ORDER = ["Migrar", "Validar", "Nos dois", "Só Alpha", "Sem contato", "Revisar cadastro"]
REFERENCE = "8feba183286e9786d206761929568e9f70d3fb10703f6be0fb6ec86af77f2bca"
PJSIP_MONITORING_ACCOUNTS = {("eveo-alpha", "sufficit-zbx-alpha"), ("eveo", "sufficit-zbx-eveo")}

def read_reference():
    # O original é imutável. As marcações da equipe pertencem à cópia de trabalho.
    if hashlib.sha256(BASE.read_bytes()).hexdigest() != REFERENCE:
        raise ValueError("Planilha de referência alterada. Use a cópia original das 19h54.")
    with zipfile.ZipFile(BASE) as z:
        strings = ["".join(i.itertext()) for i in ET.fromstring(z.read("xl/sharedStrings.xml"))]
        sheet = ET.fromstring(z.read("xl/worksheets/sheet2.xml"))
    out = {}
    for line in sheet.findall("{*}sheetData/{*}row")[3:]:
        values = {}
        for c in line:
            if c.get("t") == "s":
                values[re.sub(r"\d+", "", c.get("r"))] = strings[int(c.findtext("{*}v"))]
        code, eid = values["B"], uuid.UUID(values["F"]).hex
        if not re.fullmatch(r"000\d{7}", code) or eid in out:
            raise ValueError("Identificador ou código inválido na lista de referência")
        out[eid] = dict(name=values["A"], code=code, cid=uuid.UUID(values["G"]).hex,
                        line=line.get("r"), old=values["D"].replace("Também no Alpha","Nos dois"))
    if len(out)!=246 or len({r["code"] for r in out.values()})!=246:
        raise ValueError("Base incompleta ou ambígua")
    return out

def read_server(host, cmd):
    def config(n):
        if not re.fullmatch("[a-z0-9-]+", n):
            raise ValueError("Host não previsto no inventário")
        return json.loads((INVENTORY/n/"config.json").read_text())
    conf = config(host)
    parent = []
    if host=="eveo-alpha-data":
        container = conf["proxmox"]
        if container["host"]!="eveo-alpha-cloud" or int(container["id"])!=4102:
            raise RuntimeError("Conferir o inventário do CT de dados")
        conf = config(container["host"])
        parent = ["pct","exec",str(container["id"]),"--"]
    args=["ssh","-T","-o","ConnectTimeout=6","-o","BatchMode=yes","-o","IdentitiesOnly=yes",
          "-o","StrictHostKeyChecking=yes","-i",str(Path.home()/".ssh/id_ed25519_sufficit"),
          "-p",str(conf["ssh"]["port"]),conf["ssh"]["user"]+"@"+conf["host"]["ipv4"]]
    script="set -euo pipefail\nexport LC_ALL=C\ntest \"$(hostname -s)\" = "+shlex.quote(host)+"\n"+cmd+"\n"
    result=subprocess.run(args+parent+["bash","-s"],input=script,encoding="utf-8",capture_output=True,timeout=28)
    if result.returncode:
        raise RuntimeError("Falha na leitura de "+host+" (código "+str(result.returncode)+"). Conferir conexão e permissões.")
    return result.stdout

# A consulta extrai somente o código e a situação, nunca os endereços SIP.
SIP_CHECK = r"""timeout 12 python3 - <<'ENDPOINTS'
import json,re,subprocess,time
from pathlib import Path
data=subprocess.check_output(['asterisk','-rx','sip show peers'],timeout=8).decode('utf-8','replace')
if 'sip peers [' not in data:raise RuntimeError('CLI sem resultado válido')
peers={}
for line in data.splitlines():
    parts=line.split()
    if len(parts)<4 or parts[2]!='D' or parts[1] in ('(Unspecified)','0.0.0.0','::'):continue
    name=parts[0].split('/')[0]
    if not re.fullmatch('[0-9]{10}',name) or name in peers:
        raise RuntimeError('Novo formato de ramal, conferir antes de prosseguir')
    peers[name]=next((s for s in ('UNREACHABLE','Unmonitored','UNKNOWN','LAGGED','OK') if re.search(r'\b'+s+r'\b',line)),'?')
boot=next(int(l.split()[1]) for l in Path('/proc/stat').read_text().splitlines() if l.startswith('btime '))
print(json.dumps(dict(sip=peers,ts=int(time.time()),boot=boot)))
ENDPOINTS"""

def query(sql):
    script="""timeout 18 mysql -BN --raw --connect-timeout=4 --default-character-set=utf8mb4 dbvoiprt <<'SQL'
SET SESSION time_zone='+00:00';
SET SESSION max_statement_time=9;
START TRANSACTION WITH CONSISTENT SNAPSHOT, READ ONLY;
""" + sql + "\nROLLBACK;\nSQL"
    return [l.split("\t") for l in read_server("eveo-alpha-data",script).splitlines()]

def live():
    g=json.loads(read_server("google-voip", SIP_CHECK))
    lines=query("""SET @cut=UNIX_TIMESTAMP();
SELECT @cut;
SELECT LOWER(SUBSTRING_INDEX(id,';',1)),reg_server,MAX(FLOOR(UNIX_TIMESTAMP(updated_at_utc)))
  FROM telp_pjsip_contacts
 WHERE deleted_at_utc IS NULL AND expiration_time>@cut AND LENGTH(TRIM(uri))>0
 GROUP BY 1,2;""")
    ts=int(lines[0][0])
    if abs(ts-g["ts"])>30:
        raise RuntimeError("Coletas distantes mais de 30 segundos. Não gerado.")
    regs=collections.defaultdict(dict)
    for ident,server,t in lines[1:]:
        node={"google-voip":"google","eveo-alpha-voip":"eveo-alpha"}.get(server,server)
        if (node, ident) in PJSIP_MONITORING_ACCOUNTS:
            continue
        uid=uuid.UUID(ident).hex
        regs[node][uid]=max(regs[node].get(uid,0),int(t))
    if not regs.get("eveo-alpha"):
        raise RuntimeError("Sem registros no Alpha. Verifique a fonte antes de classificar a lista.")
    return g,ts,regs

def catalogue(g,regs,ref):
    # Validar os códigos atuais e buscar somente os cadastros pertinentes.
    codes=sorted(set(g['sip'])|{r['code'] for r in ref.values()})
    if not all(re.fullmatch("[0-9]{10}",c) for c in codes):
        raise ValueError("Código de ramal inválido")
    cset=",".join("'"+c+"'" for c in codes)
    ids=",".join("'"+str(uuid.UUID(i))+"'" for i in set(ref)|set(regs.get("google",{})))
    prefixes=",".join(str(n) for n in sorted({int(c[:6]) for c in codes}))
    # A short title identifies an extension only within the customer linked to the prefix.
    rows=query(f"""WITH legacy_codes AS (
        SELECT id, titulo AS code FROM suff_extensao
         WHERE deleted_at_utc IS NULL AND titulo IN ({cset})
        UNION
        SELECT e.id, l.login_alias FROM telp_endpoints_alias l
          JOIN suff_extensao e ON e.id=l.extension_id
           AND l.contextid=fn_guid_text_to_bin(e.idcliente)
         WHERE e.deleted_at_utc IS NULL AND l.deleted_at_utc IS NULL
           AND (l.login_alias IN ({cset})
                OR (l.extension_id IN ({ids}) AND l.login_alias REGEXP '^[0-9]{{10}}$'))
        UNION
        SELECT e.id, CONCAT(LPAD(m.codigo,6,'0'),e.titulo) FROM suff_mappings m
          JOIN suff_extensao e ON e.idcliente=fn_guid_bin_to_text(m.idcontexto)
         WHERE e.deleted_at_utc IS NULL AND m.codigo IN ({prefixes})
           AND e.titulo REGEXP '^[0-9]{{4}}$'
           AND CONCAT(LPAD(m.codigo,6,'0'),e.titulo) IN ({cset})
    ), endpoint_codes AS (
        SELECT id, GROUP_CONCAT(code ORDER BY code) AS codes FROM legacy_codes GROUP BY id
    )
    SELECT LOWER(REPLACE(e.id,'-','')),e.titulo,LOWER(REPLACE(e.idcliente,'-','')),
           HEX(CONVERT(TRIM(a.valor) USING utf8mb4)),COALESCE(c.codes,'')
      FROM suff_extensao e LEFT JOIN endpoint_codes c ON c.id=e.id
      LEFT JOIN intranet.relacionamento_Atributo a ON a.idcontato=e.idcliente AND a.chave='titulo'
     WHERE e.deleted_at_utc IS NULL AND (c.id IS NOT NULL OR e.id IN ({ids}));""")
    catalog={}
    for uid,title,cid,name,legacy_codes in rows:
        if uid in catalog: raise ValueError("Cadastro ambíguo. Conferir os nomes dos clientes.")
        catalog[uid]=dict(title=title,codes=set(legacy_codes.split(',')) if legacy_codes else set(),
                          cid=uuid.UUID(cid).hex,name=' '.join(bytes.fromhex(name).decode().split()) if name!='NULL' else '')
    return catalog

def classify(sip_statuses,g,a,boot,review=False,other=False):
    if review or other: return "Revisar cadastro"
    if a: return "Nos dois" if sip_statuses or g else "Só Alpha"
    if sip_statuses.intersection(("OK","Unmonitored")) or (g and g>=boot):return "Migrar"
    if sip_statuses or g:return "Validar"
    return "Sem contato"

def compare(ref,google,regs,cat):
    sip=google["sip"]; boot=google["boot"]
    old=regs.get("google",{});alpha=regs.get("eveo-alpha",{})
    other={uid for node,uids in regs.items() if node not in ("google","eveo-alpha") for uid in uids}
    bycode=collections.defaultdict(list)
    for uid,r in cat.items():
        for code in r["codes"]:
            bycode[code].append(uid)
    if any(len(bycode[c])!=1 for c in sip):
        raise ValueError("Código SIP sem correspondência única. Conferir o cadastro antes de classificar.")
    sip_by_id=collections.defaultdict(dict)
    for code,status in sip.items():
        sip_by_id[bycode[code][0]][code]=status
    ids=set(ref)|set(old)|set(sip_by_id)
    info={'OK':'SIP OK','Unmonitored':'SIP sem monitoramento','UNREACHABLE':'SIP sem resposta','LAGGED':'SIP lento','UNKNOWN':'SIP incerto','?':'SIP incerto'}
    rows=[]
    for uid in sorted(ids):
        entry=cat.get(uid)
        contacts=sip_by_id.get(uid,{})
        item=ref.get(uid)
        review=not entry or not entry['name']
        if item is not None:
            review=review or entry['cid']!=item['cid'] or item['code'] not in entry['codes']
        elif entry is not None:
            code=min(contacts) if contacts else entry['title']
            if not contacts and len(entry['codes'])==1:
                code=next(iter(entry['codes']))
            item=dict(name=entry['name'],code=code,cid=entry['cid'],line='—',old='Fora da lista')
        else:
            item=dict(name='Cadastro ausente',code='—',cid='—',line='—',old='Fora da lista')
        sip_statuses=set(contacts.values())
        g=old.get(uid);a=alpha.get(uid)
        state=classify(sip_statuses,g,a,boot,review,uid in other)
        signals=list(dict.fromkeys(label for status,label in info.items() if status in sip_statuses))
        if g:signals.append('PJSIP após reinício' if g>=boot else 'PJSIP anterior ao reinício')
        rows.append(dict(item,eid=uid,signals=' + '.join(signals) or '—',alpha=bool(a),state=state))
    return sorted(rows,key=lambda x:(ORDER.index(x["state"]),x["name"].casefold(),x["code"]))

def legacy_evidence(google,cat):
    # Use only a current SIP login or original extension title, never a reconstructed
    # prefix or a number from the migration spreadsheet. The web app gets no addresses.
    peers=google["sip"]
    if not peers:return []
    if len(peers)>1500 or any(not re.fullmatch("[0-9]{10}",code) for code in peers):
        raise ValueError("Lista SIP inválida")
    codes=",".join("'"+code+"'" for code in peers)
    verified=query(f"""SELECT LOWER(REPLACE(e.id,'-','')),LOWER(REPLACE(e.idcliente,'-','')),e.titulo
      FROM suff_extensao e WHERE deleted_at_utc IS NULL AND e.titulo IN ({codes})
    UNION
    SELECT LOWER(REPLACE(e.id,'-','')),LOWER(REPLACE(e.idcliente,'-','')),l.login_alias
      FROM telp_endpoints_alias l JOIN suff_extensao e ON e.id=l.extension_id AND l.contextid=fn_guid_text_to_bin(e.idcliente)
     WHERE e.deleted_at_utc IS NULL AND l.deleted_at_utc IS NULL AND l.login_alias IN ({codes});""")
    owners=collections.defaultdict(set)
    for eid,cid,code in verified:owners[code].add((eid,cid))
    return [dict(endpointId=str(uuid.UUID(eid)),contextId=str(uuid.UUID(cid)),code=code,status=peers[code])
            for code,links in owners.items() if len(links)==1 for eid,cid in links
            if eid in cat and cat[eid]["cid"]==cid and code in cat[eid]["codes"]]

INSTALL = """
import os, grp, pathlib, socket, sys, tempfile, json, time
if socket.gethostname().split('.')[0] != "eveo-apps": raise SystemExit(2)
name = 'sufftelpanel'
group = grp.getgrnam(name).gr_gid
payload = sys.stdin.buffer.read(2000001)
data = json.loads(payload)
if not 0<len(payload)<=2000000 or abs(data['ts']-time.time())>90: raise SystemExit(3)
if not len(data['rows']) >= data['base'] == 246: raise SystemExit(4)
if len({r["eid"] for r in data['rows']}) != len(data['rows']): raise SystemExit(5)
directory=pathlib.Path('/var/lib/sufficit-telephony-panel/migration')
if directory.resolve()!=directory: raise SystemExit(6)
directory.mkdir(mode=0o750,exist_ok=True)
if directory.stat().st_uid!=0: raise SystemExit(7)
os.chown(directory,0,group)
os.chmod(directory,0o750)
def install(filename,content):
    target=directory/filename
    if target.exists() and json.loads(target.read_bytes())["ts"]>content["ts"]: raise SystemExit(8)
    fd,temp=tempfile.mkstemp(dir=directory)
    try:
        with os.fdopen(fd,'wb') as f:
            f.write(json.dumps(content,ensure_ascii=True).encode())
            f.flush()
            os.fchown(f.fileno(),0,group)
            os.fchmod(f.fileno(),0o640)
            os.fsync(f.fileno())
        os.replace(temp,target)
    finally:
        pathlib.Path(temp).unlink(missing_ok=True)
legacy=data.pop("legacySip",None)
install("current.json",data)
if legacy is not None: install("legacy-sip.json",legacy)
"""
def collect():
    def stamp(t):return dt.datetime.fromtimestamp(t,TZ)
    ref=read_reference()
    g,ts,regs=live()
    cat=catalogue(g,regs,ref)
    rows=compare(ref,g,regs,cat)
    try:
        legacy=dict(ts=g["ts"],rows=legacy_evidence(g,cat))
    except (RuntimeError, ValueError, subprocess.TimeoutExpired):
        # Keep the independent report available. Never renew old SIP evidence.
        legacy=None
        print("Coleta SIP complementar indisponível. O painel descartará os registros vencidos.")
    return dict(ts=ts,rows=rows,legacySip=legacy,states=ORDER,date=stamp(ts).strftime("%d/%m/%Y às %Hh%M"),
                sip=stamp(g["ts"]).strftime("%H:%M:%S"),pjsip=stamp(ts).strftime("%H:%M:%S"),
                boot=stamp(g["boot"]).strftime("%d/%m às %Hh%M"),base=len(ref))

def publish(data):
    conf=json.loads((INVENTORY/'eveo-apps/config.json').read_text())
    if conf["host"]["name"]!="eveo-apps.sufficit.com.br": raise ValueError("Destino inválido")
    args=["ssh","-T","-o","ConnectTimeout=6","-o","BatchMode=yes","-o","IdentitiesOnly=yes",
          "-o","StrictHostKeyChecking=yes","-i",str(Path.home()/".ssh/id_ed25519_sufficit"),
          "-p",str(conf["ssh"]["port"]),conf["ssh"]["user"]+"@"+conf["host"]["ipv4"],
          "python3 -I -B -c "+shlex.quote(INSTALL)]
    subprocess.run(args,input=json.dumps(data,ensure_ascii=True).encode(),check=True,timeout=22)
    print(data['date'],len(data['rows']),dict(collections.Counter(r['state'] for r in data['rows'])))
if __name__=='__main__':
    os.umask(0o077)
    publish(collect())
