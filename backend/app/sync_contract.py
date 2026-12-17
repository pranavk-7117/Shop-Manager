from __future__ import annotations

import json
from datetime import datetime
from typing import Any

from fastapi import HTTPException

from .schemas import SyncEventInput


def canonical_payload(payload: dict[str, Any]) -> tuple[str, str]:
    try:
        canonical = json.dumps(payload, ensure_ascii=False, sort_keys=True, separators=(",", ":"), allow_nan=False)
    except (TypeError, ValueError) as error:
        raise HTTPException(status_code=422, detail="Event payload must be valid finite JSON.") from error
    import hashlib

    return canonical, hashlib.sha256(canonical.encode("utf-8")).hexdigest()


def validate_event(event: SyncEventInput) -> tuple[str, str]:
    payload = event.payload
    if not payload:
        raise HTTPException(status_code=422, detail="Event payload cannot be empty.")
    version = payload.get("schemaVersion", 1)
    if not isinstance(version, int) or isinstance(version, bool) or version < 1:
        raise HTTPException(status_code=422, detail="Unsupported event schema version.")
    embedded_id = payload.get("eventId")
    if embedded_id is not None and str(embedded_id).replace("-", "").lower() != event.event_id.hex:
        raise HTTPException(status_code=422, detail="Event ID does not match the payload eventId.")

    if event.entity_type == "sale":
        _validate_sale(payload)
    elif event.entity_type == "payment_correction":
        _required_string(payload, "billNumber")
        _required_time(payload, "createdUtc")
        _positive_integer(payload, "revision")
        if payload.get("paymentMethod") not in ("Cash", "UPI"):
            raise HTTPException(status_code=422, detail="Invalid corrected payment method.")
    elif event.entity_type == "return":
        _validate_return(payload)
    elif event.entity_type == "return_reversal":
        _required_string(payload, "returnNumber")
        _required_time(payload, "occurredUtc")
        _minor(payload, "reversedRefundMinor", allow_zero=True, maximum=2**63 - 1)
        _minor(payload, "reversedCollectedMinor", allow_zero=True, maximum=2**63 - 1)
    elif event.entity_type == "expense":
        _required_string(payload, "category")
        _minor(payload, "amountMinor")
        _required_time(payload, "occurredUtc")
    elif event.entity_type == "employee_transaction":
        _positive_integer(payload, "employeeId")
        _required_string(payload, "employeeName")
        _required_string(payload, "transactionType")
        _minor(payload, "amountMinor")
        _required_time(payload, "occurredUtc")
    elif event.entity_type == "employee_profile":
        _positive_integer(payload, "employeeId")
        _required_string(payload, "employeeCode")
        _required_string(payload, "employeeName")
        if not isinstance(payload.get("isActive"), bool):
            raise HTTPException(status_code=422, detail="Employee profile requires an active status.")
        _minor(payload, "monthlySalaryMinor", allow_zero=True)
        _required_time(payload, "occurredUtc")
    elif event.entity_type == "attendance":
        _positive_integer(payload, "employeeId")
        _required_string(payload, "employeeName")
        _required_string(payload, "workDate")
        if payload.get("status") not in {"Present", "Absent", "HalfDay", "Leave"}:
            raise HTTPException(status_code=422, detail="Attendance event has an invalid status.")
        _required_time(payload, "occurredUtc")
    elif event.entity_type == "product_snapshot":
        _required_string(payload, "barcode")
        _required_string(payload, "productName")
        _positive_integer(payload, "variantId")
        _nonnegative_integer(payload, "onHand")
        _required_time(payload, "createdUtc")
        if not isinstance(payload.get("isArchived"), bool):
            raise HTTPException(status_code=422, detail="Product snapshot requires an archive status.")
        cost = payload.get("unitCostMinor")
        if cost is not None and (not isinstance(cost, int) or isinstance(cost, bool) or cost < 0):
            raise HTTPException(status_code=422, detail="Product snapshot cost must be null or nonnegative minor units.")
    elif event.entity_type == "stock_adjustment":
        _required_string(payload, "barcode")
        _positive_integer(payload, "variantId")
        _nonnegative_integer(payload, "onHandAfter")
        delta = payload.get("quantityDelta")
        if not isinstance(delta, int) or isinstance(delta, bool) or delta == 0:
            raise HTTPException(status_code=422, detail="Stock adjustment must have a nonzero integer delta.")
        _required_time(payload, "occurredUtc")
    elif event.entity_type == "mobile_stock_adjustment":
        _required_string(payload, "barcode")
        _required_string(payload, "reason")
        delta = payload.get("quantityDelta")
        if not isinstance(delta, int) or isinstance(delta, bool) or delta == 0 or abs(delta) > 1_000_000:
            raise HTTPException(status_code=422, detail="Mobile stock adjustment must have a nonzero supported quantity delta.")
        _required_time(payload, "occurredUtc")
    elif event.entity_type == "mobile_product_creation":
        _required_string(payload, "productName")
        _required_string(payload, "category")
        if not isinstance(payload.get("description"), str) or len(payload["description"]) > 2000:
            raise HTTPException(status_code=422, detail="Product description is invalid.")
        threshold = _nonnegative_integer(payload, "lowStockThreshold")
        if threshold > 1_000_000:
            raise HTTPException(status_code=422, detail="Low-stock threshold is outside the supported range.")
        if payload.get("reviewedByAdmin") is not True:
            raise HTTPException(status_code=422, detail="Product details require administrator review.")
        variants = payload.get("variants")
        if not isinstance(variants, list) or not 1 <= len(variants) <= 20:
            raise HTTPException(status_code=422, detail="Product creation must include 1 to 20 variants.")
        combinations: set[tuple[str, str]] = set()
        for variant in variants:
            if not isinstance(variant, dict):
                raise HTTPException(status_code=422, detail="Product variant is invalid.")
            _required_string(variant, "size")
            _required_string(variant, "colour")
            if len(variant["size"]) > 20 or len(variant["colour"]) > 40:
                raise HTTPException(status_code=422, detail="Variant size or colour is too long.")
            combination = (variant["size"].strip().casefold(), variant["colour"].strip().casefold())
            if combination in combinations:
                raise HTTPException(status_code=422, detail="A product cannot repeat the same size and colour.")
            combinations.add(combination)
            quantity = _nonnegative_integer(variant, "initialQuantity")
            selling = _positive_integer(variant, "sellingMinor")
            if quantity > 1_000_000 or selling > 99_999_999_999:
                raise HTTPException(status_code=422, detail="Variant quantity or selling price is outside the supported range.")
            cost = variant.get("costMinor")
            if cost is not None and (not isinstance(cost, int) or isinstance(cost, bool) or cost < 0):
                raise HTTPException(status_code=422, detail="Variant cost must be null or nonnegative minor units.")
            if cost is not None and cost > 99_999_999_999:
                raise HTTPException(status_code=422, detail="Variant cost is outside the supported range.")
        _required_time(payload, "occurredUtc")
    canonical, digest = canonical_payload(payload)
    if len(canonical.encode("utf-8")) > 1_000_000:
        raise HTTPException(status_code=413, detail="Sync event exceeds the one-megabyte limit.")
    return canonical, digest


def _validate_sale(payload: dict[str, Any]) -> None:
    required_strings = ("billNumber", "paymentMethod", "createdUtc")
    if any(not isinstance(payload.get(key), str) or not payload[key] for key in required_strings):
        raise HTTPException(status_code=422, detail="Sale requires bill number, payment method and creation time.")
    if len(payload["billNumber"]) > 64:
        raise HTTPException(status_code=422, detail="Sale bill number is too long.")
    if payload["paymentMethod"] not in {"Cash", "UPI"}:
        raise HTTPException(status_code=422, detail="Sale payment method must be Cash or UPI.")
    try:
        created = datetime.fromisoformat(payload["createdUtc"].replace("Z", "+00:00"))
    except ValueError as error:
        raise HTTPException(status_code=422, detail="Sale creation time must be ISO-8601.") from error
    if created.tzinfo is None:
        raise HTTPException(status_code=422, detail="Sale creation time must include a timezone.")
    sale_id = payload.get("saleId")
    if not isinstance(sale_id, int) or isinstance(sale_id, bool) or sale_id <= 0:
        raise HTTPException(status_code=422, detail="Sale ID must be a positive integer.")
    total = payload.get("totalMinor")
    lines = payload.get("lines")
    if not isinstance(total, int) or isinstance(total, bool) or total <= 0:
        raise HTTPException(status_code=422, detail="Sale total must be a positive integer in minor units.")
    if not isinstance(lines, list) or not 1 <= len(lines) <= 100:
        raise HTTPException(status_code=422, detail="Sale must contain between 1 and 100 lines.")
    line_sum = 0
    for line in lines:
        if not isinstance(line, dict):
            raise HTTPException(status_code=422, detail="Sale lines must be JSON objects.")
        for key in ("barcode", "productName", "size", "colour"):
            if not isinstance(line.get(key), str) or not line[key] or len(line[key]) > 200:
                raise HTTPException(status_code=422, detail="Sale line has an invalid " + key + ".")
        quantity = line.get("quantity")
        selling = line.get("unitSellingMinor")
        line_total = line.get("lineTotalMinor")
        cost = line.get("unitCostMinor")
        if any(not isinstance(value, int) or isinstance(value, bool) for value in (quantity, selling, line_total)):
            raise HTTPException(status_code=422, detail="Sale line money and quantity values must be integers.")
        if quantity <= 0 or quantity > 1_000_000 or selling <= 0 or selling > 99_999_999_999 or line_total != quantity * selling:
            raise HTTPException(status_code=422, detail="Sale line total does not match quantity and price.")
        if cost is not None and (not isinstance(cost, int) or isinstance(cost, bool) or cost < 0 or cost > 99_999_999_999):
            raise HTTPException(status_code=422, detail="Sale line cost must be null or a nonnegative integer.")
        line_sum += line_total
    if line_sum != total:
        raise HTTPException(status_code=422, detail="Sale total does not match its line totals.")


def _return_line_total(line: dict[str, Any], total_key: str, unit_key: str) -> None:
    quantity = _positive_integer(line, "quantity")
    if quantity > 1_000_000:
        raise HTTPException(status_code=422, detail="Return quantity exceeds the desktop limit.")
    total = _minor(line, total_key, allow_zero=True, maximum=quantity * 99_999_999_999)
    if unit_key in line and total != quantity * _minor(line, unit_key, allow_zero=True):
        raise HTTPException(status_code=422, detail="Return line total does not match quantity and price.")


def _validate_return(payload: dict[str, Any]) -> None:
    for key in ("returnNumber", "originalBillNumber", "reason"):
        _required_string(payload, key)
    if payload.get("returnType") not in {"Return", "Exchange"} or payload.get("settlementMethod") not in {"Cash", "UPI"}:
        raise HTTPException(status_code=422, detail="Return type or settlement method is invalid.")
    _minor(payload, "refundMinor", allow_zero=True, maximum=2**63 - 1)
    _minor(payload, "collectedMinor", allow_zero=True, maximum=2**63 - 1)
    _required_time(payload, "createdUtc")
    lines = payload.get("lines")
    replacements = payload.get("exchangeLines")
    if not isinstance(lines, list) or not lines or not isinstance(replacements, list):
        raise HTTPException(status_code=422, detail="Return event requires return lines and exchange lines.")
    for line in lines:
        if not isinstance(line, dict) or line.get("condition") not in {"Resalable", "Damaged"}:
            raise HTTPException(status_code=422, detail="Return line is invalid.")
        _return_line_total(line, "lineRefundMinor", "unitRefundMinor")
        cost = line.get("unitCostMinor")
        if cost is not None and (not isinstance(cost, int) or isinstance(cost, bool) or cost < 0):
            raise HTTPException(status_code=422, detail="Return cost must be null or nonnegative minor units.")
    for line in replacements:
        if not isinstance(line, dict):
            raise HTTPException(status_code=422, detail="Exchange line is invalid.")
        _required_string(line, "barcode")
        _return_line_total(line, "lineTotalMinor", "unitSellingMinor")
    if bool(replacements) != (payload["returnType"] == "Exchange"):
        raise HTTPException(status_code=422, detail="Replacement lines must match the return type.")
    difference = sum(line["lineTotalMinor"] for line in replacements) - sum(
        line["lineRefundMinor"] for line in lines
    )
    if payload["refundMinor"] != max(0, -difference) or payload["collectedMinor"] != max(0, difference):
        raise HTTPException(status_code=422, detail="Return settlement does not match the line totals.")


def _required_string(payload: dict[str, Any], key: str) -> str:
    value = payload.get(key)
    if not isinstance(value, str) or not value.strip():
        raise HTTPException(status_code=422, detail="Event requires " + key + ".")
    return value


def _positive_integer(payload: dict[str, Any], key: str) -> int:
    value = payload.get(key)
    if not isinstance(value, int) or isinstance(value, bool) or value <= 0:
        raise HTTPException(status_code=422, detail=key + " must be a positive integer.")
    return value


def _nonnegative_integer(payload: dict[str, Any], key: str) -> int:
    value = payload.get(key)
    if not isinstance(value, int) or isinstance(value, bool) or value < 0:
        raise HTTPException(status_code=422, detail=key + " must be a nonnegative integer.")
    return value


def _minor(payload: dict[str, Any], key: str, allow_zero: bool = False, maximum: int = 99_999_999_999) -> int:
    value = payload.get(key)
    if not isinstance(value, int) or isinstance(value, bool) or value < (0 if allow_zero else 1) or value > maximum:
        raise HTTPException(status_code=422, detail=key + " must be a valid amount in minor units.")
    return value


def _required_time(payload: dict[str, Any], key: str) -> datetime:
    value = _required_string(payload, key)
    try:
        parsed = datetime.fromisoformat(value.replace("Z", "+00:00"))
    except ValueError as error:
        raise HTTPException(status_code=422, detail=key + " must be ISO-8601.") from error
    if parsed.tzinfo is None:
        raise HTTPException(status_code=422, detail=key + " must include a timezone.")
    return parsed
