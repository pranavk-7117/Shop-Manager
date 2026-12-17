"""Optional Windows test of HttpCloudSyncTransport over a loopback TLS socket."""
import asyncio
import base64
from datetime import datetime, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import ssl
import subprocess
import threading
from uuid import UUID, uuid4

import httpx
import pytest

from app import main
from app.repository import PostgresRepository


@pytest.mark.skipif(
    not os.getenv("GM_SMOKE_TLS_BUILD") or not os.getenv("GARMENT_MANAGER_POSTGRES_TEST_URL"),
    reason="requires Windows desktop smoke build, OpenSSL and disposable PostgreSQL",
)
def test_tls_after_commit(tmp_path, monkeypatch):
    build = os.environ["GM_SMOKE_TLS_BUILD"]
    assert build in {"x86/Debug", "x64/Debug", "x86/Release", "x64/Release"}
    exe = Path(__file__).resolve().parents[2] / "tests/desktop/bin" / build / "GarmentManager.DatabaseSmokeTest.exe"
    cert, key = tmp_path / "cert.pem", tmp_path / "key.pem"
    subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1",
                    "-subj", "/CN=127.0.0.1", "-addext", "subjectAltName=IP:127.0.0.1",
                    "-keyout", key, "-out", cert], check=True, capture_output=True)
    context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    context.load_cert_chain(cert, key)
    key.unlink()
    repo = PostgresRepository(os.environ["GARMENT_MANAGER_POSTGRES_TEST_URL"])
    repo.ensure_schema()
    monkeypatch.setattr(main.app.state, "repository_factory", lambda: repo, raising=False)
    monkeypatch.setenv("APP_ENV", "production")
    store, password = uuid4(), uuid4().hex + "Test!"
    requests = []
    commands = [str(uuid4()) for _ in range(3)]
    original_stock = {}
    acknowledgements = []

    async def forward(method, path, body, authorization):
        async with httpx.AsyncClient(transport=httpx.ASGITransport(app=main.app), base_url="https://127.0.0.1") as client:
            client.headers["Authorization"] = authorization
            if method == "GET" and not original_stock:
                inventory = (await client.get("/mobile/inventory")).json()["items"]
                item = next(row for row in inventory if row["productName"] == "Transport Product")
                original_stock.update(item)
                now = datetime.now(timezone.utc).isoformat()
                for index, barcode in ((0, item["barcode"]), (2, "UNKNOWN999")):
                    result = await client.post("/mobile/stock-adjustments", json={
                        "event_id": commands[index], "barcode": barcode, "quantity_delta": 7,
                        "reason": "TLS delivery", "occurred_utc": now,
                    })
                    assert result.json()["status"] == "pending_pc_application"
                result = await client.post("/mobile/product-creation-requests", json={
                    "event_id": commands[1], "product_name": "TLS Reviewed Tee", "category": "Tops",
                    "reviewed_by_admin": True, "occurred_utc": now,
                    "variants": [{"size": "XL", "colour": "Navy", "initial_quantity": 4,
                                  "cost_minor": 12345, "selling_minor": 23456}],
                })
                assert result.json()["status"] == "pending_pc_application"
            return await client.request(method, path, content=body, headers={"Content-Type": "application/json"})

    async def check_mobile():
        async with httpx.AsyncClient(transport=httpx.ASGITransport(app=main.app), base_url="https://127.0.0.1",
                                     headers={"Authorization": "Bearer " + token}) as client:
            for command, status in zip(commands, ("applied", "applied", "rejected")):
                result = (await client.get("/mobile/commands/" + command)).json()
                assert result["status"] == status
                if status == "rejected":
                    assert result["reason"]
            inventory = (await client.get("/mobile/inventory")).json()["items"]
            updated = next(row for row in inventory if row["barcode"] == original_stock["barcode"])
            assert updated["onHand"] == original_stock["onHand"] + 7
            tee, = [row for row in inventory if row["productName"] == "TLS Reviewed Tee"]
            assert (tee["onHand"], tee["unitCostMinor"], tee["unitSellingMinor"]) == (4, 12345, 23456)
            assert tee["size"] == "XL" and tee["colour"] == "Navy" and tee["barcode"]

    class Handler(BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"

        def do_GET(self):
            self.handle_sync()

        def do_POST(self):
            self.handle_sync()

        def handle_sync(self):
            if self.path != "/sync/events" and not self.path.startswith("/sync/mobile-stock-commands"):
                self.send_error(404)
                return
            body = self.rfile.read(int(self.headers.get("Content-Length", "0")))
            if self.path.endswith("/ack"):
                acknowledgements.append((self.path, body))
                if len(acknowledgements) == 1:
                    self.send_error(503)
                    return
            response = asyncio.run(forward(self.command, self.path, body, self.headers["Authorization"]))
            if self.path == "/sync/events":
                with repo._connect() as db:
                    rows = db.execute("SELECT event_id FROM cloud_sync_events WHERE store_id=%s", (store,))
                    committed = {row[0] for row in rows}
                requests.append((body, response.status_code, committed, self.connection.version()))
            self.close_connection = True
            self.send_response(response.status_code)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(response.content)))
            self.send_header("Connection", "close")
            self.end_headers()
            # Drop the socket mid-response only after checking the committed rows.
            self.wfile.write(response.content[:12] if len(requests) == 1 else response.content)

    repo.create_admin(store, "tls-admin", "TLS smoke", password)
    try:
        token, _, _ = repo.login(store, "tls-admin", password)
        with ThreadingHTTPServer(("127.0.0.1", 0), Handler) as server:
            server.socket = context.wrap_socket(server.socket, server_side=True)
            thread = threading.Thread(target=server.serve_forever, daemon=True)
            thread.start()
            try:
                env = dict(os.environ, GM_SMOKE_TLS_PORT=str(server.server_port), GM_SMOKE_TLS_TOKEN=token,
                           GM_SMOKE_TLS_CERT=base64.b64encode(ssl.PEM_cert_to_DER_cert(cert.read_text())).decode())
                env.pop("GM_SMOKE_SYNC_FIXTURE", None)
                run = subprocess.run([exe], env=env, timeout=180, capture_output=True)
                assert run.returncode == 0, run.stderr[-1200:]
            finally:
                server.shutdown()
                thread.join()
        assert len(requests) == 3
        assert len(acknowledgements) == 4 and acknowledgements[0] == acknowledgements[1]
        assert acknowledgements[0][0].endswith(commands[0] + "/ack")
        asyncio.run(check_mobile())
        original = requests[0][0]
        expected = {UUID(event["event_id"]) for event in json.loads(original)["events"]}
        assert expected
        for body, status, committed, version in requests[:2]:
            assert version == "TLSv1.2"
            assert status == 200
            assert body == original
            assert committed == expected
    finally:
        with repo._connect() as db:
            for table in ("cloud_sync_events", "cloud_audit_events", "cloud_login_throttles", "cloud_users"):
                db.execute(f"DELETE FROM {table} WHERE store_id=%s", (store,))
