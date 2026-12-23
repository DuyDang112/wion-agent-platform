"""Prepare real browser reconciliation fixtures in a disposable root stack."""
import json
import os
import subprocess
import sys
from uuid import uuid4


ORDER = "ORD-API-RECONCILE"


def prepare_reconciliation(stack, path, observe):
    model_deployment = stack.publish("refund-dynamic")
    restart = ("up", "-d", "--no-deps", "--force-recreate", "--wait", "--wait-timeout", "25", "agent-worker")
    try:
        os.environ["WION_MOCK_FAULT"] = "unknown"
        stack.require(*restart)
        model_run = stack.admit(model_deployment)
        stack.result(model_run, "needs_reconciliation")
    finally:
        os.environ["WION_MOCK_FAULT"] = ""
        stack.require(*restart)

    prefix = stack.project_path
    call, = [row for row in stack.api(f"{prefix}/reconciliation/models") if row["runId"] == str(model_run)]
    months = age_hold(stack, model_run, call["callId"])

    settings_path = f"{prefix}/settings"
    settings = stack.api(settings_path)
    enabled = stack.api(settings_path, {**settings, "allowMutations": True}, method="PUT")
    try:
        tool_run = stack.admit(stack.publish("order-approval-mutation"), budget=0, order=ORDER)
        gate = stack.pending_approval(tool_run)
        stack.api(stack.run_path(tool_run) + f"/approvals/{gate['nodeId']}/decision",
                  {"commandId": str(uuid4()), "decision": "approve"}, 204)
        stack.result(tool_run, "needs_reconciliation")
    finally:
        stack.api(settings_path, {**enabled, "allowMutations": settings["allowMutations"]}, method="PUT")

    def retryable():
        # The attestation must run after the relevant leases have expired.
        query = f"""
            BEGIN READ ONLY;
            SELECT NOT EXISTS (
                SELECT 1 FROM execution.activity_leases
                WHERE org='{stack.org}' AND project='{stack.project}'
                  AND (run_id='{model_run}' AND pool='agent' OR run_id='{tool_run}' AND step_key='record')
                  AND expires_at>clock_timestamp()
            );
            COMMIT;
        """
        return postgres(stack, query).strip() == "t"

    observe(retryable, bool, "reconciliation fixture sender leases")
    assert read_connector_stats(stack.compose) == {"calls": 1, "records": 1}
    path.write_text(json.dumps({
        "projectApi": prefix, "modelRun": str(model_run), "callId": call["callId"], "toolRun": str(tool_run), **months,
    }), encoding="utf-8")


def age_hold(stack, run, call):
    # Simulate a UTC rollover for the one unsettled mock call. Move only its
    # outstanding reservation so the original claim and both monthly balances agree.
    query = f"""
        BEGIN;
        CREATE TEMP TABLE browser_rollover ON COMMIT DROP AS
        SELECT org, project, run_id, call_id, reserved_usd,
            date_trunc('month', created_at AT TIME ZONE 'UTC') AS current_month,
            date_trunc('month', created_at AT TIME ZONE 'UTC') - interval '1 second' AS prior_claim
        FROM execution.model_calls
        WHERE (org,project,run_id,call_id)=('{stack.org}','{stack.project}','{run}','{call}')
          AND accounting='pending';

        UPDATE execution.model_calls m SET created_at=b.prior_claim AT TIME ZONE 'UTC'
        FROM browser_rollover b
        WHERE (m.org,m.project,m.run_id,m.call_id)=(b.org,b.project,b.run_id,b.call_id);

        UPDATE execution.monthly_budgets m SET reserved_usd=m.reserved_usd-b.reserved_usd
        FROM browser_rollover b
        WHERE m.org=b.org AND m.month=b.current_month::date
          AND ((m.kind='org' AND m.account=b.org) OR (m.kind='project' AND m.account=b.project));

        INSERT INTO execution.monthly_budgets (org,kind,account,month,reserved_usd)
        SELECT org,'org',org,date_trunc('month',prior_claim)::date,reserved_usd FROM browser_rollover
        UNION ALL
        SELECT org,'project',project,date_trunc('month',prior_claim)::date,reserved_usd FROM browser_rollover
        ON CONFLICT (org,kind,account,month) DO UPDATE
        SET reserved_usd=execution.monthly_budgets.reserved_usd+EXCLUDED.reserved_usd;

        SELECT json_build_object('priorMonth', date_trunc('month',prior_claim)::date, 'currentMonth', current_month::date)
        FROM browser_rollover;
        COMMIT;
    """
    return json.loads(postgres(stack, query))


def postgres(stack, query):
    return stack.require("exec", "-T", "postgres", "psql", "-XqAt", "-v", "ON_ERROR_STOP=1",
                         "-U", "wion", "-d", os.environ["WION_INFRA_DATABASE"], stdin=query)


def read_connector_stats(compose):
    probe = (
        "exec 3<>/dev/tcp/connector-demo/8080; "
        f"printf 'GET /stats/{ORDER} HTTP/1.0\\r\\nHost: connector-demo\\r\\n\\r\\n' >&3; "
        "cat <&3"
    )
    reply = subprocess.run([*compose, "exec", "-T", "task-worker", "bash", "-ec", probe],
                           capture_output=True, text=True, check=True, timeout=15).stdout
    headers, _, body = reply.partition("\n\n")
    assert "200 OK" in headers
    return json.loads(body)


if __name__ == "__main__":
    assert read_connector_stats(sys.argv[1:]) == {"calls": 1, "records": 1}
    print("PASS: Reconciliation and evidence replay left the synthetic connector at one send and one effect")
