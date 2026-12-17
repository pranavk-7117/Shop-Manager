"""Run a local image against an ephemeral PostgreSQL instance without publishing ports."""
import os
import subprocess
import sys
import time
from uuid import uuid4


def docker(*args, env=None, stdin=None):
    return subprocess.run(["docker", *args], check=True, text=True, input=stdin,
                          env=env, stdout=subprocess.PIPE).stdout.strip()


PROBE = """
import json, os, time, uuid
from datetime import datetime, timezone
from urllib.request import Request, urlopen
from urllib.error import HTTPError
from zoneinfo import ZoneInfo
from app.repository import get_repository

assert os.getuid() != 0
store = uuid.uuid4()
login = dict(store_id=str(store), username="tester", password="Test!" + uuid.uuid4().hex)
get_repository().create_admin(store, login["username"], "Container test", login["password"])

def call(path, body=None, token=None, proxy=True):
    headers = {"Content-Type":"application/json"}
    if proxy:
        headers["X-Forwarded-Proto"] = "https"
    if token:
        headers["Authorization"] = "Bearer " + token
    request = Request("http://127.0.0.1:8000" + path, headers=headers,
                      data=None if body is None else json.dumps(body).encode())
    with urlopen(request, timeout=5) as response:
        return json.load(response)

for attempt in range(30):
    try:
        assert call("/health") == {"status":"ok"}
        break
    except OSError:
        if attempt == 29:
            raise
        time.sleep(0.5)
try:
    call("/auth/login", login, proxy=False)
except HTTPError as error:
    assert error.code == 400
else:
    raise AssertionError("Plain HTTP accepted")
token = call("/auth/login", login)["access_token"]
event = uuid.uuid4()
now = datetime.now(timezone.utc)
day = now.astimezone(ZoneInfo("Asia/Kolkata")).date().isoformat()
line = dict(barcode="GINT0001", productName="Test tee", size="M", colour="Navy", category="Tops",
            quantity=1, unitSellingMinor=1500, unitCostMinor=500, lineTotalMinor=1500)
payload = dict(eventId=event.hex, schemaVersion=1, saleId=1, billNumber="GM-TEST-1",
               paymentMethod="Cash", totalMinor=1500, createdUtc=now.isoformat(), lines=[line])
batch = dict(events=[dict(event_id=str(event), entity_type="sale", payload=payload)])
for _ in range(2):
    assert call("/sync/events", batch, token)["acknowledged_event_ids"] == [str(event)]
stats = call("/mobile/dashboard?from_date=" + day + "&to_date=" + day, token=token)
assert stats["sale_count"] == 1 and stats["gross_profit"] == "10.00"
assert call("/mobile/sales", token=token)["count"] == 1
print("PASS: non-root API, HTTP guard, simulated proxy login, duplicate sale and mobile totals")
"""


def main(image):
    network = "gm-check-" + uuid4().hex
    env = dict(os.environ, POSTGRES_PASSWORD=uuid4().hex)
    env["DATABASE_URL"] = "postgresql://postgres:" + env["POSTGRES_PASSWORD"] + "@db/postgres"
    containers = []
    docker("network", "create", "--internal", network)
    try:
        db = docker("run", "-d", "--network", network, "--network-alias", "db",
                    "--tmpfs", "/var/lib/postgresql/data", "-e", "POSTGRES_PASSWORD",
                    "postgres:16-alpine", env=env)
        containers.append(db)
        for _ in range(60):
            try:
                docker("exec", db, "pg_isready", "-h", "127.0.0.1", "-U", "postgres")
                break
            except subprocess.CalledProcessError:
                time.sleep(1)
        else:
            raise RuntimeError("PostgreSQL did not become ready")
        for _ in range(2):
            docker("run", "--rm", "--network", network, "-e", "DATABASE_URL",
                   image, "python", "-m", "app.init_cloud_db", env=env)
        api = docker("run", "-d", "--network", network, "-e", "DATABASE_URL",
                     "-e", "TRUST_PROXY_TLS=true", image, env=env)
        containers.append(api)
        print(docker("exec", "-i", api, "python", "-", stdin=PROBE))
    finally:
        for container in reversed(containers):
            docker("rm", "-fv", container)
        docker("network", "rm", network)


if __name__ == "__main__":
    main(sys.argv[1])
