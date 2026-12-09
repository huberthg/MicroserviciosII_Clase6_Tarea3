# Ver-Trazas.py · Clase 6 · lista las trazas recientes de Jaeger (API v3 en http://localhost:16686) agrupadas por traza.
# Uso: python Ver-Trazas.py 60 [--pedido] [--ultima] [--barras]   · Elaborado por Jairo Alberto Zúñiga Gómez © 2026
# Lista las trazas recientes de Jaeger (API v3) y dibuja la cascada de la más reciente del gateway.
import sys; sys.stdout.reconfigure(encoding="utf-8")
import json, sys, urllib.request, datetime as dt, urllib.parse
J="http://localhost:16686/api/v3"
def get(u):
    return json.load(urllib.request.urlopen(u))
def trazas(servicio, segundos=120, op=None):
    ahora=dt.datetime.now(dt.UTC); q={'query.service_name':servicio,'query.start_time_min':(ahora-dt.timedelta(seconds=segundos)).isoformat().replace('+00:00','Z'),'query.start_time_max':(ahora+dt.timedelta(seconds=5)).isoformat().replace('+00:00','Z'),'query.search_depth':'50'}
    if op: q['query.operation_name']=op
    try: d=get(J+"/traces?"+urllib.parse.urlencode(q))
    except Exception as e: return {}
    por={}
    for rs in d['result']['resourceSpans']:
        svc=[a['value']['stringValue'] for a in rs['resource']['attributes'] if a['key']=='service.name'][0]
        for ss in rs['scopeSpans']:
            for s in ss['spans']:
                por.setdefault(s['traceId'],[]).append((svc,s))
    return por
if __name__=='__main__':
    seg=int(sys.argv[1]) if len(sys.argv)>1 else 60
    todos={}
    for svc in ['gateway','pedidos','notificaciones','productos','usuarios','pagos']:
        for t,sp in trazas(svc,seg).items():
            todos.setdefault(t,{})
            for svcn,s in sp: todos[t][s['spanId']]=(svcn,s)
    aparte=0
    if '--pedido' in sys.argv:   # solo el recorrido del pedido: fuera el inicio de sesión y las consultas de estado
        def raiz(sp): r=[x for x in sp.values() if not x[1].get('parentSpanId')]; return r[0][1]['name'] if r else ''
        fuera=[t for t,sp in todos.items() if raiz(sp) in ('POST api/auth/login','GET api/v1/pedidos/{id:int}')]
        aparte=len(fuera)
        for t in fuera: del todos[t]
    print("trazas en los últimos",seg,"s:",len(todos), f"(aparte: {aparte} de inicio de sesión y consulta de estado)" if aparte else "")
    orden=sorted(todos.items(), key=lambda kv: min(int(s['startTimeUnixNano']) for _,s in kv[1].values()))
    if '--ultima' in sys.argv: orden=orden[-1:]
    for t,sp in orden:
        spans=sorted(sp.values(), key=lambda x:int(x[1]['startTimeUnixNano']))
        t0=int(spans[0][1]['startTimeUnixNano'])
        raiz=[x for x in spans if not x[1].get('parentSpanId')]
        svcs=sorted(set(s for s,_ in spans))
        print(f"\n== traza {t[:8]} · {len(spans)} spans · raíz: {raiz[0][0]+' '+raiz[0][1]['name'] if raiz else '?'}")
        print(f"   servicios ({len(svcs)}): {', '.join(svcs)}")
        if '-v' in sys.argv:
            fin=max(int(s['endTimeUnixNano']) for _,s in spans); tot=max(fin-t0,1); A=30
            for svc,s in spans:
                ini=(int(s['startTimeUnixNano'])-t0)/1e6; dur=(int(s['endTimeUnixNano'])-int(s['startTimeUnixNano']))/1e6
                a=int((int(s['startTimeUnixNano'])-t0)/tot*A); b=max(1,round((int(s['endTimeUnixNano'])-int(s['startTimeUnixNano']))/tot*A))
                barra=(' '*a+'█'*b)[:A].ljust(A) if '--barras' in sys.argv else ''
                print(f"   {ini:7.1f} +{dur:6.1f} ms {barra} {svc:14} {s['name']}")
