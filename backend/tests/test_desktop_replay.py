"""Replay the synthetic SQLite smoke-test outbox after losing a response."""
import asyncio
import json
import os
import subprocess
from decimal import Decimal
from pathlib import Path
from uuid import UUID, uuid4

import httpx
import pytest

from app import main
from app.repository import PostgresRepository


@pytest.mark.skipif(
    not os.getenv("GARMENT_MANAGER_POSTGRES_TEST_URL"),
    reason="requires a synthetic desktop batch and isolated PostgreSQL",
)
@pytest.mark.parametrize("scenario", ["sales", "payroll", "exchange"])
def test_desktop_lost_ack(monkeypatch, scenario):
    payroll = scenario == "payroll"
    variable = "GM_EXCHANGE_FIXTURE" if scenario == "exchange" else "GM_SMOKE_SYNC_FIXTURE"
    if not os.getenv(variable):
        pytest.skip("Missing " + variable)
    fixture = Path(os.environ[variable] + (".payroll.json" if payroll else ""))
    batch = json.loads(fixture.read_text(encoding="utf-8-sig"))
    ids = [str(UUID(item["event_id"])) for item in batch["events"]]
    assert len(ids) == len(set(ids))
    required = {"sale", "return", "product_snapshot"}
    if payroll:
        required.update({"employee_profile", "employee_transaction", "attendance", "expense"})
    else:
        required.add("return_reversal")
        if scenario == "sales":
            required.add("stock_adjustment")
    assert required <= {item["entity_type"] for item in batch["events"]}
    repo = PostgresRepository(os.environ["GARMENT_MANAGER_POSTGRES_TEST_URL"])
    repo.ensure_schema()
    store = uuid4()
    monkeypatch.setenv("APP_ENV", "production")
    monkeypatch.setenv("SHOP_TIMEZONE", "UTC")
    monkeypatch.setattr(main.app.state, "repository_factory", lambda: repo, raising=False)
    login = {"store_id": str(store), "username": "desktop-admin", "password": "Replay!" + uuid4().hex}
    repo.create_admin(store, login["username"], "Desktop replay", login["password"])
    async def replay():
        for attempt in range(2):
            async with httpx.AsyncClient(transport=httpx.ASGITransport(app=main.app), base_url="https://testserver") as client:
                token = (await client.post("/auth/login", json=login)).json()["access_token"]
                headers = {"Authorization": "Bearer " + token}
                if payroll and attempt == 0:
                    await check_views(client, headers, batch, empty=True)
                response = await client.post("/sync/events", json=batch, headers=headers)
                assert response.status_code == 200, response.text
                if attempt:
                    assert response.json() == {"count": len(ids), "acknowledged_event_ids": ids}
                    sales = (await client.get("/mobile/sales", headers=headers)).json()["items"]
                    assert sorted(row["payload"]["billNumber"] for row in sales) == sorted(
                        item["payload"]["billNumber"] for item in batch["events"] if item["entity_type"] == "sale"
                    )
                    latest = {
                        item["payload"]["barcode"]: item["payload"]
                        for item in batch["events"] if item["entity_type"] == "product_snapshot"
                    }
                    expected = {key: row for key, row in latest.items() if not row["isArchived"]}
                    inventory = (await client.get("/mobile/inventory", headers=headers)).json()
                    assert inventory["count"] == len(expected)
                    assert {row["barcode"]: row for row in inventory["items"]} == expected
                    if payroll:
                        await check_payroll(client, headers, batch)
                        await check_views(client, headers, batch, empty=False)
                    if scenario == "exchange":
                        await check_exchange(client, headers, batch, inventory)
            with repo._connect() as connection:
                rows = connection.execute("SELECT event_id FROM cloud_sync_events WHERE store_id=%s", (store,))
                assert sorted(str(row[0]) for row in rows) == sorted(ids)
    try:
        asyncio.run(replay())
    finally:
        with repo._connect() as connection:
            for table in ("cloud_sync_events", "cloud_audit_events", "cloud_login_throttles", "cloud_users"):
                connection.execute(f"DELETE FROM {table} WHERE store_id=%s", (store,))


async def check_exchange(client, headers, batch, inventory):
    dates = [(e["payload"].get("occurredUtc") or e["payload"]["createdUtc"])[:10] for e in batch["events"]]
    params = {"from_date": min(dates), "to_date": max(dates)}
    dashboard = (await client.get("/mobile/dashboard", headers=headers, params=params)).json()
    reports = (await client.get("/mobile/reports", headers=headers, params=params)).json()
    assert dashboard["gross_sales"] == "6205.50"
    assert dashboard["exchange_count"] == dashboard["return_count"] == 2
    assert dashboard["refunds"] == "100.00"
    assert dashboard["net_sales"] == dashboard["upi_sales"] == "6314.50"
    assert dashboard["gross_profit"] == dashboard["operating_profit"] == "3164.50"
    assert reports["stock_value"] == "11850.00"
    assert {row["size"]: row["onHand"] for row in inventory["items"]} == {"S": 80, "L": 78}
    assert [(row["category"], row["quantity"], row["sales"]) for row in reports["categories"]] == [
        ("Tops", 42, "6314.50")
    ]
    sizes = {row["barcode"]: row["size"] for row in inventory["items"]}
    assert sorted((sizes[row["barcode"]], row["quantity"], row["sales"]) for row in reports["top_products"]) == [
        ("L", 22, "4400.00"), ("S", 20, "1914.50")
    ]
    assert sum(Decimal(row["net_sales"]) for row in reports["daily_trend"]) == Decimal("6314.50")


async def check_payroll(client, headers, batch):
    staff = (await client.get("/mobile/employees", headers=headers)).json()
    profile, = staff["profiles"]
    employee = profile["payload"]
    assert employee["employeeCode"] == "EMP-001" and employee["isActive"] is False
    assert employee["monthlySalaryMinor"] == 3_000_000
    attendance, = staff["attendance"]
    assert attendance["payload"]["status"] == "HalfDay"
    assert attendance["payload"]["note"] == "Updated shift record"
    ledger = [item["payload"] for item in staff["transactions"]]
    assert all(item["employeeId"] == employee["employeeId"] for item in ledger)
    assert sorted((row["transactionType"], row["amountMinor"]) for row in ledger) == [
        ("Advance", 300_000), ("AdvanceRepayment", 1), ("AdvanceRepayment", 50_000),
        ("LoanDisbursement", 500_000), ("LoanRepayment", 100_000),
        ("SalaryPayment", 1_000_000), ("SalaryPayment", 2_000_000),
    ]
    expenses = (await client.get("/mobile/expenses", headers=headers)).json()["items"]
    assert sorted((row["payload"]["category"], row["payload"]["amountMinor"]) for row in expenses) == [
        ("Salaries", 1_000_000), ("Salaries", 2_000_000), ("Utilities", 350),
    ]
    dates = [(e["payload"].get("occurredUtc") or e["payload"]["createdUtc"])[:10] for e in batch["events"]]
    dashboard = (await client.get("/mobile/dashboard", headers=headers, params={
        "from_date": min(dates), "to_date": max(dates),
    })).json()
    assert dashboard["expenses"] == "30003.50"
    assert dashboard["gross_sales"] == "55.00" and dashboard["net_sales"] == "30.00"
    # The second sale lacks a cost. Showing a numerical profit would overstate earnings.
    assert dashboard["gross_profit"] is None and dashboard["operating_profit"] is None


async def check_views(client, headers, batch, empty):
    if os.getenv("GM_TEST_MOBILE_VIEWS") != "1":
        return
    dates = [(e["payload"].get("occurredUtc") or e["payload"]["createdUtc"])[:10] for e in batch["events"]]
    params = {"from_date": min(dates), "to_date": max(dates)}
    views = {"empty": empty, "range": {"fromDate": min(dates), "toDate": max(dates)}}
    for route in ("sales", "inventory", "reports", "sync-status", "employees", "expenses", "dashboard"):
        query = params if route in ("dashboard", "reports") else {}
        response = await client.get("/mobile/" + route, headers=headers, params=query)
        response.raise_for_status()
        views[route] = response.json()
    script = Path(__file__).resolve().parents[2] / "tests/mobile/api-views.test.cjs"
    subprocess.run(["node", script], input=json.dumps(views).encode(), check=True, timeout=30)
