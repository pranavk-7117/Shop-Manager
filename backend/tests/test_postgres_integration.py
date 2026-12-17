from __future__ import annotations

import os
import asyncio
from datetime import date, datetime, timedelta, timezone
from uuid import uuid4

import httpx
import pytest

from app import main
from app.repository import PostgresRepository


@pytest.mark.skipif(not os.environ.get("GARMENT_MANAGER_POSTGRES_TEST_URL"), reason="isolated PostgreSQL test URL is not configured")
def test_real_postgres_schema_auth_sale_sync_and_product_command_idempotency(monkeypatch):
    repository = PostgresRepository(os.environ["GARMENT_MANAGER_POSTGRES_TEST_URL"])
    repository.ensure_schema()
    repository.ensure_schema()

    store_id = uuid4()
    other_store_id = uuid4()
    event_id = uuid4()
    repository.create_admin(store_id, "postgres-admin", "PostgreSQL Admin", "Cloud!Password123")
    repository.create_admin(other_store_id, "postgres-admin", "Other Store Admin", "Cloud!Password123")
    monkeypatch.setenv("APP_ENV", "production")
    monkeypatch.setenv("SHOP_TIMEZONE", "UTC")
    main.app.state.repository_factory = lambda: repository
    try:
        async def exercise_http_routes():
            transport = httpx.ASGITransport(app=main.app)
            async with httpx.AsyncClient(transport=transport, base_url="https://testserver") as client:
                async with httpx.AsyncClient(transport=transport, base_url="http://testserver") as insecure_client:
                    login_body = {"username": "postgres-admin", "password": "Cloud!Password123", "store_id": str(store_id)}
                    insecure_login = await insecure_client.post("/auth/login", json=login_body)
                    assert insecure_login.status_code == 400

                login_response = await client.post("/auth/login", json=login_body)
                assert login_response.status_code == 200
                token = login_response.json()["access_token"]
                headers = {"Authorization": "Bearer " + token}
                identity = await client.get("/auth/me", headers=headers)
                assert identity.json()["store_id"] == str(store_id)

                sale_time = datetime.now(timezone.utc) - timedelta(days=1)
                sale_id = uuid4()
                bill_number = "GM-INT-" + sale_id.hex[:16]
                sale_payload = {
                    "eventId": sale_id.hex,
                    "schemaVersion": 1,
                    "saleId": 1,
                    "billNumber": bill_number,
                    "paymentMethod": "Cash",
                    "totalMinor": 1500,
                    "createdUtc": sale_time.isoformat(),
                    "lines": [{"barcode": "GINT0001", "productName": "Integration tee", "size": "M", "colour": "Navy", "category": "Tops", "quantity": 1, "unitSellingMinor": 1500, "unitCostMinor": 500, "lineTotalMinor": 1500}],
                }
                sale_event = {"event_id": str(sale_id), "entity_type": "sale", "payload": sale_payload}
                sale_batch = {"events": [sale_event]}
                responses = await asyncio.gather(
                    *(client.post("/sync/events", json=sale_batch, headers=headers) for _ in range(6))
                )
                for response in responses:
                    assert response.status_code == 200
                    assert response.json() == {"acknowledged_event_ids": [str(sale_id)], "count": 1}

                sales_view = await client.get("/mobile/sales?limit=50", headers=headers)
                assert sales_view.status_code == 200 and sales_view.json()["count"] == 1
                assert sales_view.json()["items"][0]["payload"]["billNumber"] == bill_number
                assert sales_view.json()["items"][0]["total_amount"] == "15.00"
                shop_day = sale_time.date().isoformat()
                dashboard = await client.get("/mobile/dashboard", params={"from_date": shop_day, "to_date": shop_day}, headers=headers)
                assert dashboard.status_code == 200
                assert dashboard.json()["gross_sales"] == "15.00" and dashboard.json()["gross_profit"] == "10.00"

                return_id = uuid4()
                return_number = "RT-INT-" + return_id.hex[:12]
                returned_payload = {
                    "eventId": return_id.hex, "schemaVersion": 1, "returnNumber": return_number,
                    "originalBillNumber": bill_number, "returnType": "Return", "settlementMethod": "Cash",
                    "refundMinor": 1500, "collectedMinor": 0, "reason": "Integration return",
                    "createdUtc": sale_time.isoformat(),
                    "lines": [{
                        "originalSaleLineId": 1, "variantId": 1, "barcode": "GINT0001",
                        "productName": "Integration tee", "size": "M", "colour": "Navy", "category": "Tops",
                        "quantity": 1, "condition": "Resalable", "unitRefundMinor": 1500,
                        "lineRefundMinor": 1500, "unitCostMinor": 500,
                    }],
                    "exchangeLines": [],
                }
                returned = await client.post("/sync/events", json={"events": [{
                    "event_id": str(return_id), "entity_type": "return", "payload": returned_payload,
                }]}, headers=headers)
                assert returned.status_code == 200
                report = await client.get("/mobile/reports", params={"from_date": shop_day, "to_date": shop_day}, headers=headers)
                assert report.status_code == 200
                assert report.json()["top_products"][0]["quantity"] == 0 and report.json()["top_products"][0]["sales"] == "0.00"
                assert report.json()["categories"][0]["category"] == "Tops" and report.json()["categories"][0]["quantity"] == 0
                assert report.json()["daily_trend"][0]["net_sales"] == "0.00"

                reversal_id = uuid4()
                reversal_payload = {
                    "eventId": reversal_id.hex, "schemaVersion": 1, "returnNumber": return_number,
                    "occurredUtc": (sale_time + timedelta(days=1)).isoformat(), "reason": "Next-day reversal",
                    "reversedRefundMinor": 1500, "reversedCollectedMinor": 0,
                }
                reversal = await client.post("/sync/events", json={"events": [{
                    "event_id": str(reversal_id), "entity_type": "return_reversal", "payload": reversal_payload,
                }]}, headers=headers)
                assert reversal.status_code == 200
                restored_report = await client.get("/mobile/reports", params={"from_date": shop_day, "to_date": shop_day}, headers=headers)
                assert restored_report.status_code == 200
                assert restored_report.json()["top_products"][0]["quantity"] == 1 and restored_report.json()["top_products"][0]["sales"] == "15.00"
                assert restored_report.json()["categories"][0]["quantity"] == 1 and restored_report.json()["categories"][0]["sales"] == "15.00"
                assert restored_report.json()["daily_trend"][0]["net_sales"] == "15.00"
                for day, net, profit in [(shop_day, "15.00", "10.00"), (reversal_payload["occurredUtc"][:10], "0.00", "0.00")]:
                    totals = await client.get("/mobile/dashboard", params={"from_date": day, "to_date": day}, headers=headers)
                    assert totals.status_code == 200
                    assert totals.json()["return_count"] == 0 and totals.json()["refunds"] == "0.00"
                    assert totals.json()["net_sales"] == net and totals.json()["gross_profit"] == profit
                # Raw history must still contain the original return and its reversal.
                assert len(list(repository.iter_events(store_id, "return"))) == 1
                assert len(list(repository.iter_events(store_id, "return_reversal"))) == 1

                batch_first_id = uuid4()
                batch_first_payload = dict(sale_payload, eventId=batch_first_id.hex, saleId=2, billNumber="GM-INT-BATCH-" + batch_first_id.hex[:12])
                conflicting_bill_id = uuid4()
                conflicting_bill_payload = dict(sale_payload, eventId=conflicting_bill_id.hex, saleId=3)
                partial_batch = await client.post("/sync/events", json={"events": [
                    {"event_id": str(batch_first_id), "entity_type": "sale", "payload": batch_first_payload},
                    {"event_id": str(conflicting_bill_id), "entity_type": "sale", "payload": conflicting_bill_payload},
                ]}, headers=headers)
                assert partial_batch.status_code == 409
                sales_after_rollback = await client.get("/mobile/sales?limit=50", headers=headers)
                assert sales_after_rollback.status_code == 200 and sales_after_rollback.json()["count"] == 1
                assert all(item["eventId"] != str(batch_first_id) for item in sales_after_rollback.json()["items"])

                changed_payload = dict(sale_payload, totalMinor=1600, lines=[dict(sale_payload["lines"][0], unitSellingMinor=1600, lineTotalMinor=1600)])
                changed_event_retry = await client.post("/sync/events", json={"events": [{**sale_event, "payload": changed_payload}]}, headers=headers)
                assert changed_event_retry.status_code == 409
                duplicate_bill_id = uuid4()
                duplicate_bill_payload = dict(sale_payload, eventId=duplicate_bill_id.hex, saleId=2)
                duplicate_bill = await client.post("/sync/events", json={"events": [{"event_id": str(duplicate_bill_id), "entity_type": "sale", "payload": duplicate_bill_payload}]}, headers=headers)
                assert duplicate_bill.status_code == 409

                request_body = {
                    "event_id": str(event_id),
                    "product_name": "PostgreSQL integration tee",
                    "category": "T-Shirts",
                    "variants": [{"size": "M", "colour": "Navy", "initial_quantity": 3, "selling_minor": 1500}],
                    "reviewed_by_admin": True,
                    "occurred_utc": datetime.now(timezone.utc).isoformat(),
                }
                for field in ("selling_minor", "cost_minor"):
                    invalid = {**request_body, "variants": [{**request_body["variants"][0], field: 100_000_000_000}]}
                    rejected = await client.post("/mobile/product-creation-requests", json=invalid, headers=headers)
                    assert rejected.status_code == 422
                request_body["variants"][0]["selling_minor"] = 99_999_999_999
                accepted = await client.post("/mobile/product-creation-requests", json=request_body, headers=headers)
                retried = await client.post("/mobile/product-creation-requests", json=request_body, headers=headers)
                assert accepted.status_code == 200 and accepted.json() == retried.json()
                assert accepted.json()["status"] == "pending_pc_application"

                pending = (await client.get("/sync/mobile-stock-commands", headers=headers)).json()
                matching = [item for item in pending["items"] if item["eventId"] == str(event_id)]
                assert len(matching) == 1 and matching[0]["entityType"] == "mobile_product_creation"

                reason = "Integration test rejection"
                ack = await client.post("/sync/mobile-stock-commands/" + str(event_id) + "/ack", json={"result": "rejected", "reason": reason}, headers=headers)
                assert ack.status_code == 200 and ack.json()["reason"] == reason
                status = await client.get("/mobile/commands/" + str(event_id), headers=headers)
                assert status.status_code == 200 and status.json()["status"] == "rejected" and status.json()["reason"] == reason
                pending_after_ack = (await client.get("/sync/mobile-stock-commands", headers=headers)).json()["items"]
                assert all(item["eventId"] != str(event_id) for item in pending_after_ack)

                changed_body = dict(request_body, product_name="Changed retry")
                conflict = await client.post("/mobile/product-creation-requests", json=changed_body, headers=headers)
                assert conflict.status_code == 409

                other_login = await client.post("/auth/login", json=dict(login_body, store_id=str(other_store_id)))
                other_headers = {"Authorization": "Bearer " + other_login.json()["access_token"]}
                isolated = await client.get("/mobile/commands/" + str(event_id), headers=other_headers)
                assert other_login.status_code == 200 and isolated.status_code == 404
                isolated_sales = await client.get("/mobile/sales?limit=50", headers=other_headers)
                assert isolated_sales.status_code == 200 and isolated_sales.json()["count"] == 0
                # A matching number at a different store must remain active.
                other_return = await client.post("/sync/events", headers=other_headers, json={"events": [{
                    "event_id": str(return_id), "entity_type": "return", "payload": returned_payload,
                }]})
                assert other_return.status_code == 200
                other_day = await client.get("/mobile/dashboard", headers=other_headers,
                                             params={"from_date": shop_day, "to_date": shop_day})
                assert other_day.json()["return_count"] == 1 and other_day.json()["refunds"] == "15.00"

                logout = await client.post("/auth/logout", headers=headers)
                revoked_session = await client.get("/auth/me", headers=headers)
                assert logout.status_code == 200 and revoked_session.status_code == 401

        asyncio.run(exercise_http_routes())
    finally:
        with repository._connect() as connection:
            with connection.cursor() as cursor:
                store_ids = (store_id, other_store_id)
                cursor.execute("DELETE FROM cloud_sync_events WHERE store_id IN (%s,%s)", store_ids)
                cursor.execute("DELETE FROM cloud_audit_events WHERE store_id IN (%s,%s)", store_ids)
                cursor.execute("DELETE FROM cloud_login_throttles WHERE store_id IN (%s,%s)", store_ids)
                cursor.execute("DELETE FROM cloud_users WHERE store_id IN (%s,%s)", store_ids)
        main.app.state.__dict__.pop("repository_factory", None)
