from __future__ import annotations

import base64
import json
from datetime import date, datetime, timedelta, timezone
from uuid import UUID, uuid4

import pytest
from fastapi import HTTPException
from fastapi.security import HTTPAuthorizationCredentials
from starlette.requests import Request

from app import main
from app.repository import MemoryRepository
from app.schemas import LoginRequest, MobileProductCreationRequest, MobileProductVariant, MobileStockAdjustmentRequest, MobileStockCommandAck, ProductImageSuggestionRequest, SyncBatch

STORE_ID = UUID("a5caa5f0-5d29-46c0-b1ef-000000000001")


def test_bulk_return_and_reversal_sync(repository):
    principal = principal_for(login()["access_token"])
    stamp = datetime.now(timezone.utc).isoformat()
    total = 100_000_000_000
    events = []
    for kind, fields in [
        ("return", dict(originalBillNumber="B1", returnType="Return", settlementMethod="Cash",
                        refundMinor=total, collectedMinor=0, createdUtc=stamp, exchangeLines=[],
                        lines=[dict(quantity=2, condition="Resalable", unitRefundMinor=total // 2,
                                    lineRefundMinor=total, unitCostMinor=0)])),
        ("return_reversal", dict(reversedRefundMinor=total, reversedCollectedMinor=0, occurredUtc=stamp)),
    ]:
        key = uuid4()
        fields.update(eventId=key.hex, schemaVersion=1, returnNumber="R1", reason="Bulk return")
        events.append(dict(event_id=str(key), entity_type=kind, payload=fields))
    day = datetime.fromisoformat(stamp).date()
    line = events[0]["payload"]["lines"][0]
    for invalid in ({"quantity": 1}, {"quantity": 1_000_001}, {"unitRefundMinor": 1}):
        bad = {**events[0], "payload": {**events[0]["payload"], "lines": [{**line, **invalid}]}}
        with pytest.raises(HTTPException) as exc:
            main.receive_events(SyncBatch.model_validate({"events": [bad]}), make_request(), principal)
        assert exc.value.status_code == 422
    for event, expected in zip(events, ["-1000000000.00", "0.00"]):
        main.receive_events(SyncBatch.model_validate({"events": [event]}), make_request(), principal)
        assert main.mobile_dashboard(day, day, principal)["net_sales"] == expected


def test_report_start_before_utc_range(repository, monkeypatch):
    monkeypatch.setenv("SHOP_TIMEZONE", "Asia/Kolkata")
    principal = principal_for(login()["access_token"])
    for route in (main.mobile_dashboard, main.mobile_reports):
        with pytest.raises(HTTPException) as exc:
            route(date.min, date.min, principal)
        assert exc.value.status_code == 422


def test_shop_midnight_precedes_server_midnight(repository, monkeypatch):
    principal = principal_for(login()["access_token"])
    class ServerDate(date):
        @classmethod
        def today(cls):
            return date(2026, 10, 4)

    class Clock(datetime):
        @classmethod
        def now(cls, tz=None):
            return datetime(2026, 10, 4, 18, 31, tzinfo=timezone.utc).astimezone(tz)

    monkeypatch.setenv("SHOP_TIMEZONE", "Asia/Kolkata")
    monkeypatch.setattr(main, "date", ServerDate)
    monkeypatch.setattr(main, "datetime", Clock)
    day = date(2026, 10, 5)
    for stamp in ("18:29:59", "18:30:00"):
        payload = sale_event()["payload"]
        payload["createdUtc"] = f"2026-10-04T{stamp}Z"
        repository.events[(principal.store_id, str(uuid4()))] = ("fixture", payload, "sale")
    assert main.mobile_dashboard(day, day, principal)["sale_count"] == 1
    assert main.mobile_reports(day, day, principal)["daily_trend"] == [
        {"date": day.isoformat(), "net_sales": "12.00"}]
    for route in (main.mobile_dashboard, main.mobile_reports):
        with pytest.raises(HTTPException) as exc:
            route(day, day + timedelta(days=1), principal)
        assert exc.value.status_code == 422


def test_report_includes_history_beyond_list_limits(repository):
    principal = principal_for(login()["access_token"])
    day = date(2026, 10, 5)
    for index in range(5001):
        payload = sale_event()["payload"]
        payload.update(createdUtc="2026-10-05T10:00:00Z", saleId=index+1, billNumber=f"B{index}")
        repository.events[(principal.store_id, str(uuid4()))] = ("fixture", payload, "sale")
    summary = main.mobile_dashboard(day, day, principal)
    assert summary["sale_count"] == 5001
    assert summary["gross_sales"] == "60012.00"
    assert main.mobile_reports(day, day, principal)["top_products"][0]["quantity"] == 5001
    assert len(repository.list_events(principal.store_id, "sale", 10)) == 10


def make_request(scheme: str = "https") -> Request:
    return Request({
        "type": "http", "asgi": {"version": "3.0"}, "http_version": "1.1",
        "method": "POST", "scheme": scheme, "path": "/", "raw_path": b"/",
        "query_string": b"", "headers": [], "client": ("test", 12345),
        "server": ("test", 443 if scheme == "https" else 80),
    })


def sale_event(event_id: UUID | None = None, price: int = 1200) -> dict:
    event_id = event_id or uuid4()
    return {
        "event_id": str(event_id),
        "entity_type": "sale",
        "payload": {
            "eventId": event_id.hex,
            "saleId": 1,
            "billNumber": "GM-20261205-000001",
            "paymentMethod": "Cash",
            "totalMinor": price,
            "createdUtc": datetime.now(timezone.utc).isoformat(),
            "lines": [{
                "barcode": "G1234567", "productName": "Test Tee", "size": "M", "colour": "Blue",
                "quantity": 1, "unitSellingMinor": price, "unitCostMinor": 500, "lineTotalMinor": price,
            }],
        },
    }


@pytest.fixture
def repository(monkeypatch):
    monkeypatch.setenv("APP_ENV", "test")
    monkeypatch.setenv("SHOP_TIMEZONE", "UTC")
    store = MemoryRepository()
    store.add_admin(STORE_ID, "cloudadmin", "Cloud Admin", "Cloud!Password123")
    main.app.state.repository_factory = lambda: store
    yield store
    main.app.state.__dict__.pop("repository_factory", None)


def login(username="cloudadmin", password="Cloud!Password123", store_id=STORE_ID):
    return main.login(LoginRequest(username=username, password=password, store_id=store_id), make_request())


def principal_for(token: str):
    return main._current_principal(make_request(), HTTPAuthorizationCredentials(scheme="Bearer", credentials=token))


def test_cloud_money_format_preserves_cents_beyond_float_precision():
    assert main._money(9007199254740993) == "90071992547409.93"
    assert main._money(-9007199254740993) == "-90071992547409.93"
    assert main._money(0) == "0.00"


def test_mobile_sales_returns_exact_display_amount_for_large_sale(repository):
    principal = principal_for(login()["access_token"])
    event = sale_event(price=99_999_999_999)
    quantity = 100_000
    total = 99_999_999_999 * quantity
    event["payload"]["totalMinor"] = total
    event["payload"]["lines"][0].update({"quantity": quantity, "lineTotalMinor": total})
    main.receive_events(SyncBatch.model_validate({"events": [event]}), make_request(), principal)

    result = main.mobile_sales(50, principal)
    assert result["items"][0]["total_amount"] == "99999999999000.00"
    assert result["items"][0]["payload"]["totalMinor"] == total


def test_auth_sync_idempotency_conflict_and_store_isolation(repository):
    session = login()
    principal = principal_for(session["access_token"])
    assert principal.role == "admin" and main.who_am_i(principal)["store_id"] == principal.store_id
    with pytest.raises(HTTPException) as unauthorized:
        main._current_principal(make_request(), None)
    assert unauthorized.value.status_code == 401

    event = sale_event()
    batch = SyncBatch.model_validate({"events": [event]})
    first = main.receive_events(batch, make_request(), principal)
    second = main.receive_events(batch, make_request(), principal)
    assert first["count"] == 1 and second["acknowledged_event_ids"] == [event["event_id"]]
    assert len(repository.events) == 1

    conflicting = sale_event(UUID(event["event_id"]), price=1300)
    with pytest.raises(HTTPException) as conflict:
        main.receive_events(SyncBatch.model_validate({"events": [conflicting]}), make_request(), principal)
    assert conflict.value.status_code == 409 and len(repository.events) == 1
    duplicate_bill = sale_event(price=1500)
    with pytest.raises(HTTPException) as business_conflict:
        main.receive_events(SyncBatch.model_validate({"events": [duplicate_bill]}), make_request(), principal)
    assert business_conflict.value.status_code == 409 and len(repository.events) == 1

    summary = main.mobile_dashboard(datetime.now(timezone.utc).date(), datetime.now(timezone.utc).date(), principal)
    assert summary["sale_count"] == 1 and summary["gross_sales"] == "12.00"
    assert summary["cash_sales"] == "12.00" and summary["gross_profit"] == "7.00"
    assert main.mobile_sales(50, principal)["count"] == 1
    sync_status = main.mobile_sync_status(principal)
    assert sync_status["accepted_event_counts"]["sale"] == 1
    assert "unsent local PC events are not visible" in sync_status["status_scope"]

    return_id = uuid4()
    expense_id = uuid4()
    return_payload = {
        "eventId": return_id.hex, "schemaVersion": 1, "returnNumber": "RT-20261205-000001",
        "originalBillNumber": "GM-20261205-000001", "returnType": "Return", "settlementMethod": "Cash",
        "refundMinor": 1200, "collectedMinor": 0, "reason": "Wrong size", "createdUtc": datetime.now(timezone.utc).isoformat(),
        "lines": [{"quantity": 1, "condition": "Resalable", "lineRefundMinor": 1200, "unitCostMinor": 500}], "exchangeLines": [],
    }
    expense_payload = {"eventId": expense_id.hex, "schemaVersion": 1, "category": "Utilities", "amountMinor": 200, "occurredUtc": datetime.now(timezone.utc).isoformat()}
    main.receive_events(SyncBatch.model_validate({"events": [
        {"event_id": str(return_id), "entity_type": "return", "payload": return_payload},
        {"event_id": str(expense_id), "entity_type": "expense", "payload": expense_payload},
    ]}), make_request(), principal)
    adjusted = main.mobile_dashboard(datetime.now(timezone.utc).date(), datetime.now(timezone.utc).date(), principal)
    assert adjusted["net_sales"] == "0.00" and adjusted["refunds"] == "12.00" and adjusted["cash_sales"] == "0.00"
    assert adjusted["return_count"] == 1 and adjusted["gross_profit"] == "0.00" and adjusted["expenses"] == "2.00" and adjusted["operating_profit"] == "-2.00"

    reversal_id = uuid4()
    reversal_payload = {"eventId": reversal_id.hex, "schemaVersion": 1, "returnNumber": "RT-20261205-000001", "occurredUtc": datetime.now(timezone.utc).isoformat(), "reason": "Mistaken return", "reversedRefundMinor": 1200, "reversedCollectedMinor": 0}
    main.receive_events(SyncBatch.model_validate({"events": [{"event_id": str(reversal_id), "entity_type": "return_reversal", "payload": reversal_payload}]}), make_request(), principal)
    corrected = main.mobile_dashboard(datetime.now(timezone.utc).date(), datetime.now(timezone.utc).date(), principal)
    assert corrected["return_count"] == 0 and corrected["net_sales"] == "12.00" and corrected["gross_profit"] == "7.00" and corrected["operating_profit"] == "5.00"

    other_store = uuid4()
    repository.add_admin(other_store, "otheradmin", "Other Store", "Other!Password123")
    other_session = login("otheradmin", "Other!Password123", other_store)
    other_principal = principal_for(other_session["access_token"])
    assert main.mobile_sales(50, other_principal)["count"] == 0
    assert main.mobile_sync_status(other_principal)["accepted_event_counts"] == {}


def test_rejects_bad_financial_payload_duplicate_batch_ids_and_revoked_token(repository):
    session = login()
    principal = principal_for(session["access_token"])
    invalid = sale_event()
    invalid["payload"]["totalMinor"] += 1
    with pytest.raises(HTTPException) as bad_payload:
        main.receive_events(SyncBatch.model_validate({"events": [invalid]}), make_request(), principal)
    assert bad_payload.value.status_code == 422

    duplicate = sale_event()
    with pytest.raises(HTTPException) as duplicate_batch:
        main.receive_events(SyncBatch.model_validate({"events": [duplicate, duplicate]}), make_request(), principal)
    assert duplicate_batch.value.status_code == 422

    credentials = HTTPAuthorizationCredentials(scheme="Bearer", credentials=session["access_token"])
    assert main.logout(make_request(), principal, credentials) == {"status": "signed_out"}
    with pytest.raises(HTTPException) as revoked:
        principal_for(session["access_token"])
    assert revoked.value.status_code == 401


def test_authentication_requires_https_outside_test_mode(repository, monkeypatch):
    monkeypatch.setenv("APP_ENV", "production")
    with pytest.raises(HTTPException) as rejected:
        main.login(LoginRequest(username="cloudadmin", password="Cloud!Password123", store_id=STORE_ID), make_request("http"))
    assert rejected.value.status_code == 400


def test_cloud_login_locks_after_five_bad_passwords(repository):
    for _ in range(5):
        with pytest.raises(HTTPException) as rejected:
            login(password="Wrong!Password123")
        assert rejected.value.status_code == 401
    with pytest.raises(HTTPException) as locked:
        login()
    assert locked.value.status_code == 401


def test_mobile_limits_count_current_records(repository):
    principal = principal_for(login()["access_token"])
    for i, key in enumerate([1, 2, 2, 3]):
        for kind, payload in [
            ("product_snapshot", {"barcode": str(key), "isArchived": key == 3, "onHand": i}),
            ("employee_profile", {"employeeId": key, "employeeName": str(i)}),
            ("attendance", {"employeeId": key, "workDate": "2026-10-01", "status": str(i)}),
        ]:
            repository.events[(principal.store_id, str(uuid4()))] = ("fixture", payload, kind)
    staff = main.mobile_employees(3, principal)
    assert [row["payload"]["employeeName"] for row in staff["profiles"]] == ["3", "2", "0"]
    assert [row["payload"]["status"] for row in staff["attendance"]] == ["3", "2", "0"]
    assert [row["onHand"] for row in main.mobile_inventory(2, principal)["items"]] == [2, 0]
    assert main.mobile_inventory(1, principal)["count"] == 1


def test_mobile_inventory_uses_latest_snapshots_and_hides_archived_variants(repository):
    session = login()
    principal = principal_for(session["access_token"])

    def snapshot(barcode: str, name: str, archived: bool = False) -> dict:
        event_id = uuid4()
        return {
            "event_id": str(event_id),
            "entity_type": "product_snapshot",
            "payload": {
                "eventId": event_id.hex,
                "schemaVersion": 1,
                "createdUtc": datetime.now(timezone.utc).isoformat(),
                "barcode": barcode,
                "variantId": 1 if barcode == "GACTIVE1" else 2,
                "productName": name,
                "size": "M",
                "colour": "Blue",
                "onHand": 7,
                "lowStockThreshold": 8,
                "isArchived": archived,
                "unitCostMinor": 500,
            },
        }

    active = snapshot("GACTIVE1", "Current Tee")
    archived = snapshot("GARCHIV1", "Archived Tee")
    main.receive_events(SyncBatch.model_validate({"events": [active, archived]}), make_request(), principal)
    later_archive = snapshot("GARCHIV1", "Archived Tee", archived=True)
    main.receive_events(SyncBatch.model_validate({"events": [later_archive]}), make_request(), principal)

    result = main.mobile_inventory(100, principal)
    assert result["count"] == 1
    assert result["items"][0]["barcode"] == "GACTIVE1"
    reports = main.mobile_reports(datetime.now(timezone.utc).date(), datetime.now(timezone.utc).date(), principal)
    assert reports["low_stock_count"] == 1 and reports["low_stock"][0]["barcode"] == "GACTIVE1"
    assert reports["stock_value"] == "35.00" and reports["variants_with_unknown_cost"] == 0


def test_mobile_employee_and_expense_views_use_synchronized_events(repository):
    session = login()
    principal = principal_for(session["access_token"])
    events = []
    for entity_type, payload in [
        ("employee_profile", {"employeeId": 7, "employeeCode": "EMP-7", "employeeName": "Asha", "phone": "", "jobTitle": "Sales", "monthlySalaryMinor": 3000000, "isActive": True}),
        ("employee_transaction", {"employeeId": 7, "employeeName": "Asha", "transactionType": "Advance", "amountMinor": 25000}),
        ("attendance", {"employeeId": 7, "employeeName": "Asha", "workDate": "2026-12-05", "status": "Present"}),
        ("expense", {"category": "Utilities", "amountMinor": 12000, "description": "Power"}),
    ]:
        event_id = uuid4()
        payload.update({"eventId": event_id.hex, "schemaVersion": 1, "occurredUtc": datetime.now(timezone.utc).isoformat()})
        events.append({"event_id": str(event_id), "entity_type": entity_type, "payload": payload})
    main.receive_events(SyncBatch.model_validate({"events": events}), make_request(), principal)

    employees = main.mobile_employees(100, principal)
    expenses = main.mobile_expenses(100, principal)
    assert len(employees["profiles"]) == 1 and employees["profiles"][0]["employeeCode"] == "EMP-7"
    assert len(employees["transactions"]) == 1 and len(employees["attendance"]) == 1
    assert expenses["count"] == 1 and expenses["items"][0]["payload"]["amountMinor"] == 12000


def test_mobile_reports_use_real_synced_sales_and_date_filters(repository):
    session = login()
    principal = principal_for(session["access_token"])
    event_id = uuid4()
    event = sale_event(event_id, 2400)
    event["payload"]["lines"][0]["quantity"] = 2
    event["payload"]["lines"][0]["unitSellingMinor"] = 1200
    event["payload"]["lines"][0]["lineTotalMinor"] = 2400
    event["payload"]["lines"][0]["category"] = "T-Shirts"
    main.receive_events(SyncBatch.model_validate({"events": [event]}), make_request(), principal)

    reports = main.mobile_reports(datetime.now(timezone.utc).date(), datetime.now(timezone.utc).date(), principal)
    assert reports["top_products"][0]["quantity"] == 2
    assert reports["top_products"][0]["sales"] == "24.00"
    assert reports["categories"][0]["category"] == "T-Shirts"
    assert reports["categories"][0]["sales"] == "24.00"
    assert reports["daily_trend"][0]["net_sales"] == "24.00"
    with pytest.raises(HTTPException) as invalid_range:
        main.mobile_reports(datetime.now(timezone.utc).date(), datetime.now(timezone.utc).date() + timedelta(days=1), principal)
    assert invalid_range.value.status_code == 422


@pytest.mark.parametrize("replacement,refund,collected,price,net", [
    (700, 0, 200, "7.00", "22.00"),
    (500, 0, 0, "5.00", "20.00"),
    (300, 200, 0, "3.00", "18.00"),
])
def test_mobile_report_categories_and_products_net_returns_exchanges_and_reversals(repository, replacement, refund, collected, price, net):
    principal = principal_for(login()["access_token"])
    now = datetime.now(timezone.utc).isoformat()
    snapshots = []
    for variant_id, barcode, name, category in [
        (10, "GTEE0001", "Basic Tee", "Tops"),
        (11, "GSKIRT01", "Summer Skirt", "Bottoms"),
    ]:
        event_id = uuid4()
        snapshots.append({
            "event_id": str(event_id),
            "entity_type": "product_snapshot",
            "payload": {
                "eventId": event_id.hex, "schemaVersion": 1, "createdUtc": now,
                "barcode": barcode, "variantId": variant_id, "productName": name,
                "category": category, "size": "M", "colour": "Blue", "onHand": 5,
                "lowStockThreshold": 1, "isArchived": False, "unitCostMinor": 400,
            },
        })
    sale = sale_event(price=2000)
    sale["payload"]["lines"][0].update({
        "barcode": "GTEE0001", "productName": "Basic Tee", "category": "Tops",
        "variantId": 10, "quantity": 2, "unitSellingMinor": 1000,
        "unitCostMinor": 400, "lineTotalMinor": 2000,
    })
    sale["payload"]["createdUtc"] = now
    return_id = uuid4()
    return_number = "RT-REPORT-0001"
    returned = {
        "event_id": str(return_id),
        "entity_type": "return",
        "payload": {
            "eventId": return_id.hex, "schemaVersion": 1,
            "returnNumber": return_number, "originalBillNumber": sale["payload"]["billNumber"],
            "returnType": "Exchange", "settlementMethod": "Cash", "refundMinor": refund,
            "collectedMinor": collected, "reason": "Size exchange", "createdUtc": now,
            "lines": [{"variantId": 10, "quantity": 1, "condition": "Resalable", "lineRefundMinor": 500, "unitCostMinor": 400}],
            "exchangeLines": [{"variantId": 11, "barcode": "GSKIRT01", "productName": "Summer Skirt", "quantity": 1, "lineTotalMinor": replacement}],
        },
    }
    invalid = {**returned, "payload": {**returned["payload"], "refundMinor": refund + 1}}
    with pytest.raises(HTTPException) as exc:
        main.receive_events(SyncBatch.model_validate({"events": [invalid]}), make_request(), principal)
    assert exc.value.status_code == 422
    main.receive_events(SyncBatch.model_validate({"events": snapshots + [sale, returned]}), make_request(), principal)

    report = main.mobile_reports(datetime.now(timezone.utc).date(), datetime.now(timezone.utc).date(), principal)
    products = {item["barcode"]: item for item in report["top_products"]}
    categories = {item["category"]: item for item in report["categories"]}
    assert products["GTEE0001"]["quantity"] == 1 and products["GTEE0001"]["sales"] == "15.00"
    assert products["GSKIRT01"]["quantity"] == 1 and products["GSKIRT01"]["sales"] == price
    assert categories["Tops"]["quantity"] == 1 and categories["Tops"]["sales"] == "15.00"
    assert categories["Bottoms"]["quantity"] == 1 and categories["Bottoms"]["sales"] == price
    assert report["daily_trend"][0]["net_sales"] == net

    day = datetime.fromisoformat(now).date()
    summary = main.mobile_dashboard(day, day, principal)
    assert summary["net_sales"] == summary["cash_sales"] == net

    reversal_id = uuid4()
    reversal = {
        "event_id": str(reversal_id),
        "entity_type": "return_reversal",
        "payload": {
            "eventId": reversal_id.hex, "schemaVersion": 1, "returnNumber": return_number,
            "occurredUtc": now, "reason": "Incorrect exchange", "reversedRefundMinor": refund,
            "reversedCollectedMinor": collected,
        },
    }
    main.receive_events(SyncBatch.model_validate({"events": [reversal]}), make_request(), principal)
    reversed_report = main.mobile_reports(datetime.now(timezone.utc).date(), datetime.now(timezone.utc).date(), principal)
    assert len(reversed_report["top_products"]) == 1
    assert reversed_report["top_products"][0]["barcode"] == "GTEE0001"
    assert reversed_report["top_products"][0]["quantity"] == 2
    assert reversed_report["top_products"][0]["sales"] == "20.00"
    assert reversed_report["categories"] == [{"category": "Tops", "quantity": 2, "salesMinor": 2000, "sales": "20.00"}]
    assert reversed_report["daily_trend"][0]["net_sales"] == "20.00"


def test_mobile_stock_adjustment_is_idempotent_and_waits_for_desktop(repository):
    session = login()
    principal = principal_for(session["access_token"])
    event_id = uuid4()
    request = MobileStockAdjustmentRequest(
        event_id=event_id,
        barcode="G1234567",
        quantity_delta=4,
        reason="Received stock",
        occurred_utc=datetime.now(timezone.utc),
    )
    accepted = main.request_mobile_stock_adjustment(request, make_request(), principal)
    retry = main.request_mobile_stock_adjustment(request, make_request(), principal)
    assert accepted == retry == {"event_id": str(event_id), "status": "pending_pc_application"}
    pending = main.pending_mobile_stock_commands(100, principal)
    assert pending["count"] == 1 and pending["items"][0]["payload"]["quantityDelta"] == 4

    with pytest.raises(HTTPException) as conflict:
        main.request_mobile_stock_adjustment(request.model_copy(update={"quantity_delta": 5}), make_request(), principal)
    assert conflict.value.status_code == 409

    ack = MobileStockCommandAck(result="applied")
    assert main.acknowledge_mobile_stock_command(event_id, ack, make_request(), principal)["status"] == "applied"
    assert main.acknowledge_mobile_stock_command(event_id, ack, make_request(), principal)["status"] == "applied"
    assert main.pending_mobile_stock_commands(100, principal)["count"] == 0
    with pytest.raises(HTTPException) as bad_ack:
        main.acknowledge_mobile_stock_command(uuid4(), ack, make_request(), principal)
    assert bad_ack.value.status_code == 404


def test_reviewed_mobile_product_creation_is_a_desktop_command(repository):
    session = login()
    principal = principal_for(session["access_token"])
    event_id = uuid4()
    request = MobileProductCreationRequest(
        event_id=event_id,
        product_name="Reviewed phone tee",
        description="Blue cotton tee",
        category="T-Shirts",
        low_stock_threshold=2,
        variants=[
            MobileProductVariant(size="S", colour="Blue", initial_quantity=3, cost_minor=30000, selling_minor=80000),
            MobileProductVariant(size="M", colour="Blue", initial_quantity=5, cost_minor=30000, selling_minor=80000),
        ],
        reviewed_by_admin=True,
        occurred_utc=datetime.now(timezone.utc),
    )
    first = main.request_mobile_product_creation(request, make_request(), principal)
    retry = main.request_mobile_product_creation(request, make_request(), principal)
    assert first == retry == {"event_id": str(event_id), "status": "pending_pc_application"}
    queued = main.pending_mobile_stock_commands(100, principal)
    assert queued["count"] == 1 and queued["items"][0]["entityType"] == "mobile_product_creation"
    assert queued["items"][0]["payload"]["variants"][1]["initialQuantity"] == 5
    assert main.mobile_command_status(event_id, principal)["status"] == "pending_pc_application"

    with pytest.raises(HTTPException) as conflict:
        main.request_mobile_product_creation(request.model_copy(update={"product_name": "Changed retry"}), make_request(), principal)
    assert conflict.value.status_code == 409
    with pytest.raises(HTTPException) as unreviewed:
        main.request_mobile_product_creation(request.model_copy(update={"reviewed_by_admin": False}), make_request(), principal)
    assert unreviewed.value.status_code == 422

    ack = MobileStockCommandAck(result="applied")
    assert main.acknowledge_mobile_stock_command(event_id, ack, make_request(), principal)["status"] == "applied"
    assert main.pending_mobile_stock_commands(100, principal)["count"] == 0
    assert main.mobile_command_status(event_id, principal)["status"] == "applied"
    other_store = uuid4()
    repository.add_admin(other_store, "commandother", "Other Store", "Other!Password123")
    other_session = login("commandother", "Other!Password123", other_store)
    with pytest.raises(HTTPException) as other_store_status:
        main.mobile_command_status(event_id, principal_for(other_session["access_token"]))
    assert other_store_status.value.status_code == 404

    rejected_id = uuid4()
    rejected_request = request.model_copy(update={"event_id": rejected_id, "product_name": "Rejected candidate"})
    main.request_mobile_product_creation(rejected_request, make_request(), principal)
    rejected_ack = MobileStockCommandAck(result="rejected", reason="This size and colour already exist.")
    main.acknowledge_mobile_stock_command(rejected_id, rejected_ack, make_request(), principal)
    status = main.mobile_command_status(rejected_id, principal)
    assert status["status"] == "rejected" and status["reason"] == rejected_ack.reason
    with pytest.raises(HTTPException) as changed_ack:
        main.acknowledge_mobile_stock_command(rejected_id, MobileStockCommandAck(result="rejected", reason="Different retry"), make_request(), principal)
    assert changed_ack.value.status_code == 404


def test_product_image_suggestions_require_configuration_and_admin_review(repository, monkeypatch):
    session = login()
    principal = principal_for(session["access_token"])
    from io import BytesIO
    from PIL import Image

    def fixture(fmt, size=(64, 64)):
        with BytesIO() as buffer:
            Image.new("RGB", size, "blue").save(buffer, format=fmt)
            return buffer.getvalue()

    image = fixture("JPEG")
    request = ProductImageSuggestionRequest(image_mime_type="image/jpeg", image_base64=base64.b64encode(image).decode("ascii"))
    monkeypatch.delenv("OPENAI_API_KEY", raising=False)
    monkeypatch.delenv("OPENAI_VISION_MODEL", raising=False)
    with pytest.raises(HTTPException) as unconfigured:
        main.suggest_product_from_image(request, make_request(), principal)
    assert unconfigured.value.status_code == 503

    monkeypatch.setenv("OPENAI_API_KEY", "test-key")
    monkeypatch.setenv("OPENAI_VISION_MODEL", "test-vision-model")
    suggestion = {
        "product_name": "Striped cotton tee", "category": "T-Shirts", "colour": "Blue and white",
        "description": "Short sleeve striped shirt", "visible_text": "Size M / Made in India", "barcode_candidate": "8901234567890", "confidence": 0.76, "needs_review": True,
    }

    class FakeResponse:
        def __enter__(self):
            return self

        def __exit__(self, *_args):
            return None

        def read(self, _limit):
            return json.dumps({"output_text": json.dumps(suggestion)}).encode("utf-8")

    sent = {}

    def fake_urlopen(outgoing, timeout):
        sent.update(json.loads(outgoing.data.decode("utf-8")))
        sent["timeout"] = timeout
        return FakeResponse()

    monkeypatch.setattr(main, "urlopen", fake_urlopen)
    animated = BytesIO()
    frame = Image.new("RGB", (64, 64), "blue")
    frame.save(animated, format="PNG", save_all=True, append_images=[Image.new("RGB", frame.size, "red")])
    for mime, data, status in (
        ("image/png", animated.getvalue(), 422),
        ("image/jpeg", b"\xff\xd8\xff" + b"garment-image-data" * 4, 422),
        ("image/jpeg", image[:-20], 422),
        ("image/png", fixture("PNG")[:60], 422),
        ("image/webp", fixture("WEBP")[:32], 422),
        ("image/png", fixture("PNG", (4096, 4097)), 413),
    ):
        photo = ProductImageSuggestionRequest(image_mime_type=mime, image_base64=base64.b64encode(data).decode("ascii"))
        with pytest.raises(HTTPException) as invalid:
            main.suggest_product_from_image(photo, make_request(), principal)
        assert invalid.value.status_code == status
        assert not sent
    for fmt in ("PNG", "WEBP"):
        photo = ProductImageSuggestionRequest(image_mime_type="image/" + fmt.lower(), image_base64=base64.b64encode(fixture(fmt)).decode("ascii"))
        assert main.suggest_product_from_image(photo, make_request(), principal)["requires_admin_confirmation"]
    result = main.suggest_product_from_image(request, make_request(), principal)
    assert result["suggestion"] == suggestion and result["requires_admin_confirmation"] is True
    assert sent["store"] is False and sent["model"] == "test-vision-model" and sent["timeout"] == 25
    assert sent["input"][0]["content"][1]["detail"] == "high"
    assert sent["text"]["format"]["schema"]["properties"]["colour"]["maxLength"] == 40
    original = suggestion.copy()
    invoice = request.model_copy(update={"purpose": "invoice"})
    suggestion.clear()
    suggestion["rows"] = [{"name": "Formal Pant", "size": "32", "colour": "Blue", "quantity": "3", "unit_cost": "230.00", "selling_price": ""}]
    result = main.suggest_product_from_image(invoice, make_request(), principal)
    assert result["requires_admin_confirmation"] and result["rows"] == suggestion["rows"]
    assert sent["text"]["format"]["name"] == "supplier_invoice" and sent["store"] is False
    suggestion["rows"][0]["quantity"] = False
    with pytest.raises(HTTPException) as malformed_invoice:
        main.suggest_product_from_image(invoice, make_request(), principal)
    assert malformed_invoice.value.status_code == 502
    suggestion.clear()
    suggestion.update(original)
    for change in ({"colour": "x" * 41}, {"barcode_candidate": "12²45"}, {"extra": "unexpected"}):
        suggestion.update(change)
        with pytest.raises(HTTPException) as malformed:
            main.suggest_product_from_image(request, make_request(), principal)
        assert malformed.value.status_code == 502
        suggestion.clear()
        suggestion.update(original)
    suggestion.update(colour="x" * 40, needs_review=False)
    assert main.suggest_product_from_image(request, make_request(), principal)["requires_admin_confirmation"]

    invalid_barcode = dict(suggestion, barcode_candidate="12O45")
    class InvalidBarcodeResponse(FakeResponse):
        def read(self, _limit):
            return json.dumps({"output_text": json.dumps(invalid_barcode)}).encode("utf-8")

    monkeypatch.setattr(main, "urlopen", lambda *_args, **_kwargs: InvalidBarcodeResponse())
    with pytest.raises(HTTPException) as invalid_barcode_result:
        main.suggest_product_from_image(request, make_request(), principal)
    assert invalid_barcode_result.value.status_code == 502

    bad_image = ProductImageSuggestionRequest(image_mime_type="image/png", image_base64=base64.b64encode(image).decode("ascii"))
    with pytest.raises(HTTPException) as mismatched_type:
        main.suggest_product_from_image(bad_image, make_request(), principal)
    assert mismatched_type.value.status_code == 422

    class InvalidProviderResponse(FakeResponse):
        def read(self, _limit):
            return b"[]"

    monkeypatch.setattr(main, "urlopen", lambda *_args, **_kwargs: InvalidProviderResponse())
    with pytest.raises(HTTPException) as malformed_provider:
        main.suggest_product_from_image(request, make_request(), principal)
    assert malformed_provider.value.status_code == 502


def test_payment_revision_order_and_original_sale(repository):
    principal = principal_for(login()["access_token"])
    sale = sale_event()
    payload = sale["payload"]
    changes = [{"entity_type": "payment_correction", "event_id": str(uuid4()),
                "payload": {"revision": revision, "paymentMethod": method,
                            "billNumber": payload["billNumber"], "createdUtc": payload["createdUtc"]}}
               for revision, method in [(2, "UPI"), (1, "Cash")]]
    main.receive_events(SyncBatch.model_validate({"events": [sale, *changes]}), make_request(), principal)
    assert main.mobile_sales(5, principal)["items"][0]["payload"]["paymentMethod"] == "UPI"
    assert repository.list_events(principal.store_id, "sale", 1)[0]["payload"]["paymentMethod"] == "Cash"
    day = datetime.fromisoformat(payload["createdUtc"]).astimezone(main.ZoneInfo("Asia/Kolkata")).date()
    dashboard = main.mobile_dashboard(day, day, principal)
    assert float(dashboard["upi_sales"]) == 12 and float(dashboard["cash_sales"]) == 0
