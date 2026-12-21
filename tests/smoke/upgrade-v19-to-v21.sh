#!/bin/bash
set -euo pipefail
# Run only as an unprivileged user on an isolated test host.
# Requires built v1.9 and candidate Debug solutions and native PostgreSQL + Temporal dev CLI.
[[ "${WION_TEST_DISPOSABLE_UPGRADE:-}" == true ]] || { echo "Opt in to disposable upgrade test"; exit 1; }
root=$(cd "$(dirname "$0")/../.." && pwd)
old=$(cd "${WION_TEST_V19_ROOT:?Set exact extracted v1.9 source root}" && pwd)
PG_BIN=${PG_BIN:-$(pg_config --bindir)}
temporal_bin=${TEMPORAL_BIN:-temporal}
PG_SHARE=${PG_SHARE:-$(pg_config --sharedir)}
# Never attach to a preexisting DB/service on a used port.
python3 - <<'PORTCHECK'
import socket
for p in (55459,57260,18180,18181,18182,18183,18184,18185,18190,18191):
    with socket.socket() as sock:
        sock.bind(('127.0.0.1',p))
PORTCHECK
cd "$root"
for var in $(compgen -e | grep -E '^(WION_|TEMPORAL_|OPENAI_API_KEY$)' || true); do unset "$var"; done
ulimit -c 0
d=$(mktemp -d "${TMPDIR:-/tmp}/wionagent-upgrade.XXXXXX")
echo "Upgrade/native demo logs: $d"
trap 'jobs -pr | xargs -r kill 2>/dev/null || true; wait || true' EXIT
"$PG_BIN/initdb" -D "$d/pg" -U wion -A trust --locale=C --encoding=UTF8 -L "$PG_SHARE" >"$d/init.log" 2>&1
"$PG_BIN/postgres" -D "$d/pg" -h 127.0.0.1 -p 55459 -c unix_socket_directories='' >"$d/pg.log" 2>&1 &
"$temporal_bin" server start-dev --ip 127.0.0.1 --port 57260 --headless --db-filename "$d/temporal.db" >"$d/temporal.log" 2>&1 &
for i in $(seq 1 30); do
  python3 -c 'import socket;socket.create_connection(("127.0.0.1",55459),1).close();socket.create_connection(("127.0.0.1",57260),1).close()' 2>/dev/null && break
  sleep 1
done
psql() { "$PG_BIN/psql" -h 127.0.0.1 -p 55459 -U wion -d postgres -v ON_ERROR_STOP=1 "$@"; }
for f in "$old"/deploy/postgres/*.sql; do psql -f "$f" >>"$d/migrations.log" 2>&1; done
export WION_ADMIN_CONNECTION='Host=127.0.0.1;Port=55459;Database=postgres;Username=wion'
export WION_CONNECTION='Host=127.0.0.1;Port=55459;Database=postgres;Username=wion_runtime;Password=wion-runtime-local;Maximum Pool Size=24'
export WION_CONTROL_CONNECTION='Host=127.0.0.1;Port=55459;Database=postgres;Username=wion_control;Password=wion-control-local;Maximum Pool Size=24'
export WION_CREDENTIAL_KEY_BASE64="Hh0cGxoZGBcWFRQTEhEQDw4NDAsKCQgHBgUEAwIBAAA=" WION_CREDENTIAL_KEY_ID=local-provider
export WION_ARTIFACT_KEY_BASE64='AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=' WION_ARTIFACT_KEY_ID=local-v1
export TEMPORAL_ADDRESS=127.0.0.1:57260 TEMPORAL_NAMESPACE=default WION_WORKER_MODE=shared
export WION_BOOTSTRAP_LOCAL_MEMBERS=true WION_AUTH_MODE=local WION_SWAGGER_ENABLED=true
export WION_ALLOW_LOCAL_HTTP=true WION_CONNECTOR_BASE_URL=http://127.0.0.1:18180 WION_METRICS_ENABLED=true
for pool in agent tool workflow operator dispatch activity; do export "WION_${pool^^}_TOKEN=local-$pool-token-change-me-01"; done
for role in reader editor publisher operator platform-admin; do k=${role^^}; k=${k//-/_}; export "WION_API_${k}_TOKEN=local-api-$role-token-change-me-01"; done
export WION_API_URL=http://127.0.0.1:18190
export WION_SMOKE_DIR="$d"
dotnet "$old/src/ControlPlane/ControlPlane.Bootstrap/bin/Debug/net10.0/WionAgent.ControlPlane.Bootstrap.dll"
ASPNETCORE_URLS=http://127.0.0.1:18180 dotnet "$old/examples/OrderConnector.Api/bin/Debug/net10.0/WionAgent.Examples.OrderConnector.Api.dll" >"$d/connector.log" 2>&1 &
old_pids=()
for name in Workflow Activity Tool DurableDispatch; do
  dotnet "$old/src/ExecutionPlane/Workers/$name.Worker/bin/Debug/net10.0/WionAgent.$name.Worker.dll" >"$d/old-$name.log" 2>&1 &
  old_pids+=("$!")
done
dotnet "$old/src/ExecutionPlane/Workers/Agent.Worker/bin/Debug/net10.0/WionAgent.Agent.Worker.dll" >"$d/old-agent.log" 2>&1 &
agent=$!
ASPNETCORE_URLS="$WION_API_URL" dotnet "$old/src/ControlPlane/ControlPlane.Api/bin/Debug/net10.0/WionAgent.ControlPlane.Api.dll" >"$d/old-api.log" 2>&1 &
old_pids+=("$!")
for i in $(seq 1 30); do curl -fsS "$WION_API_URL/healthz" >/dev/null 2>&1 && break; sleep 1; done
python3 "$old/examples/control-plane/demo.py"
kill "$agent"; wait "$agent" || true
WION_MOCK_FAULT=unknown dotnet "$old/src/ExecutionPlane/Workers/Agent.Worker/bin/Debug/net10.0/WionAgent.Agent.Worker.dll" >"$d/old-agent-unknown.log" 2>&1 &
old_pids+=("$!")
python3 - <<'PY'
import json, os, uuid, urllib.request,time,pathlib
base=os.environ['WION_API_URL']
prefix='/v1/organizations/10000000-0000-4000-8000-000000000001/projects/10000000-0000-4000-8000-000000000002'
def call(method,path,data=None):
 r=urllib.request.Request(base+prefix+path,method=method,headers={'Authorization':'Bearer '+os.environ['WION_API_PLATFORM_ADMIN_TOKEN'],'Content-Type':'application/json'},data=json.dumps(data).encode() if data is not None else None)
 with urllib.request.urlopen(r,timeout=15) as result:
  raw=result.read(); return json.loads(raw) if raw else None
# v1.9 project-owned custom rate card; v2.0 must preserve the same ID and exact pin.
model=call('POST','/governance/model-versions',{'provider':'mock','inputUsdPerToken':.000003,'outputUsdPerToken':.000006,'cachedInputUsdPerToken':0})
disabled=call('POST','/governance/model-versions',{'provider':'mock','inputUsdPerToken':.000004,'outputUsdPerToken':.000006,'cachedInputUsdPerToken':0})
call('PUT','/governance/model-versions/'+disabled['id'],{'expectedRevision':1,'enabled':False})
bundle=call('GET','/catalog/examples/order-agent-collaboration')
bundle['modelVersionId']=model['id']
dep=call('POST','/workflows/publish',bundle)['deploymentId']; run=str(uuid.uuid4())
body={'runId':run,'deploymentId':dep,'budgetUsd':.05,'input':{'orderId':'ORD-1001'}}
call('POST','/runs',body)
for _ in range(120):
 s=call('GET','/runs/'+run)
 if s['status'] not in ('accepted','running','cancel_requested'): break
 time.sleep(.25)
assert s['status']=='needs_reconciliation' and s['reserved']>0,s
pending=[x for x in call('GET','/reconciliation/models') if x['runId']==run]
assert pending
pathlib.Path(os.environ['WION_SMOKE_DIR'],'state.json').write_text(json.dumps({'bundle':bundle,'dep':dep,'run':run,'body':body,'pending':pending,'old':s,'model':model,'disabled':disabled,'monthly':call('GET','/finops/monthly')}))
print('v1.9 pending hold captured:',len(pending),s['reserved'])
PY
kill "${old_pids[@]}"; for p in "${old_pids[@]}"; do wait "$p" || true; done
run=$(python3 -c 'import os,json;print(json.load(open(os.environ["WION_SMOKE_DIR"]+"/state.json"))["run"])')
psql -f deploy/postgres/004-model-catalog.sql >>"$d/migrations.log" 2>&1
echo '004 applied to populated v1.9 DB.'
psql -f deploy/postgres/005-provider-connections.sql >>"$d/migrations.log" 2>&1
echo '005 applied to populated v2.0 schema.'
psql -f deploy/postgres/006-mcp-refresh.sql >>"$d/migrations.log" 2>&1
echo '006 applied to populated v2.1 schema.'
psql -f deploy/postgres/007-declarative-tasks.sql >>"$d/migrations.log" 2>&1
echo '007 applied to populated v2.2 schema.'
psql -f tests/smoke/provider-mcp-permissions.sql >>"$d/migrations.log" 2>&1
psql -f tests/smoke/model-catalog-permissions.sql >>"$d/migrations.log" 2>&1
echo 'Catalog DB role grants, immutable columns and tenant RLS verified.'
psql -Atc "SELECT count(*) FROM execution.platform_model_catalog"
psql -Atc "SELECT count(*) FROM execution.organization_model_access"
psql -Atc "SELECT count(*) FROM execution.project_model_access"
psql -Atc "SELECT kind,month,reserved_usd,spent_usd FROM execution.monthly_budgets ORDER BY kind,month"
dotnet src/ControlPlane/ControlPlane.Bootstrap/bin/Debug/net10.0/WionAgent.ControlPlane.Bootstrap.dll
for name in Execution.Task Execution.Agent DurableDispatch; do
  port=18181; case "$name" in Execution.Agent) port=18183;; DurableDispatch) port=18185;; esac
  WION_WORKER_PROBE_PORT="$port" dotnet "src/ExecutionPlane/Workers/$name.Worker/bin/Debug/net10.0/WionAgent.$name.Worker.dll" >"$d/new-$name.log" 2>&1 &
done
# API production guard: local+non-TLS fails before serving.
set +e
WION_PRODUCTION=true ASPNETCORE_URLS=http://127.0.0.1:18191 dotnet src/ControlPlane/ControlPlane.Api/bin/Debug/net10.0/WionAgent.ControlPlane.Api.dll >"$d/guard.log" 2>&1
status=$?
set -e
test "$status" -ne 0
grep -q 'Production requires verified database TLS' "$d/guard.log"
echo 'Production guard denied insecure local configuration.'
ASPNETCORE_URLS="$WION_API_URL" dotnet src/ControlPlane/ControlPlane.Api/bin/Debug/net10.0/WionAgent.ControlPlane.Api.dll >"$d/new-api.log" 2>&1 &
for i in $(seq 1 30); do curl -fsS "$WION_API_URL/readyz" >/dev/null 2>&1 && break; sleep 1; done
for port in 18181 18183 18185; do
  for i in $(seq 1 15); do curl -fsS "http://127.0.0.1:$port/readyz" >/dev/null 2>&1 && break; sleep 1; done
  curl -fsS "http://127.0.0.1:$port/readyz"
  curl -fsS "http://127.0.0.1:$port/metrics" | grep -q 'wionagent_worker_ready 1'
done
curl -fsS "$WION_API_URL/swagger/v1/swagger.json" | python3 -c 'import json,sys;s=json.load(sys.stdin);assert any("platform/model-versions" in p for p in s["paths"]) and any("model-entitlements" in p for p in s["paths"]);print("Swagger paths:",len(s["paths"]))'
python3 - <<'PY'
import json,os,urllib.request,pathlib,datetime
state=json.loads(pathlib.Path(os.environ['WION_SMOKE_DIR'],'state.json').read_text())
base=os.environ['WION_API_URL']
prefix='/v1/organizations/10000000-0000-4000-8000-000000000001/projects/10000000-0000-4000-8000-000000000002'
def call(method,path,data=None):
 r=urllib.request.Request(base+prefix+path,method=method,headers={'Authorization':'Bearer '+os.environ['WION_API_PLATFORM_ADMIN_TOKEN'],'Content-Type':'application/json'},data=json.dumps(data).encode() if data is not None else None)
 with urllib.request.urlopen(r,timeout=15) as result:
  raw=result.read(); return json.loads(raw) if raw else None
assert call('POST','/workflows/publish',state['bundle'])['deploymentId']==state['dep']
call('POST','/runs',state['body'])
old=call('GET','/runs/'+state['run'])
assert old['modelCalls']==state['old']['modelCalls'] and old['reserved']==state['old']['reserved']
present=call('GET','/finops/monthly')
assert present==state['monthly'], (present,state['monthly'])
entries=call('GET','/model-entitlements')
entry=next(x for x in entries if x['id']==state['model']['id'])
assert entry['effectiveEnabled'] and entry['revision']==1 and entry['price']==state['model']['price']
disabled=next(x for x in entries if x['id']==state['disabled']['id'])
assert not disabled['enabled'] and not disabled['effectiveEnabled'] and not disabled['organizationEnabled'] and disabled['revision']==2
assert disabled['price']==state['disabled']['price']
for n,x in enumerate(state['pending']):
 path='/reconciliation/runs/'+state['run']+'/models/'+x['callId']
 proof={'inputTokens':100,'outputTokens':20,'cachedTokens':0,'evidenceId':'upgrade-smoke-'+str(n)}
 call('POST',path,proof); call('POST',path,proof)
after=call('GET','/finops/monthly')
assert after['reservedUsd']==0 and after['spentUsd']>present['spentUsd']
assert call('GET','/runs/'+state['run'])['modelCalls']==old['modelCalls']
print('Deployment ID unchanged, duplicate admission retained receipt; custom price pin migrated; pending holds and monthly totals preserved and reconciled exactly once.')
PY
python3 examples/control-plane/demo.py
python3 examples/control-plane/multi_tenant_demo.py
python3 examples/control-plane/enterprise_governance_demo.py
echo 'Upgrade + three native demos + probes passed.'
