from __future__ import annotations

from datetime import datetime
from typing import Any, Literal
from uuid import UUID

from pydantic import BaseModel, ConfigDict, Field


class LoginRequest(BaseModel):
    model_config = ConfigDict(extra="forbid")
    username: str = Field(min_length=1, max_length=48)
    password: str = Field(min_length=10, max_length=256)
    store_id: UUID


class SyncEventInput(BaseModel):
    model_config = ConfigDict(extra="forbid")
    event_id: UUID
    entity_type: Literal[
        "sale", "payment_correction", "return", "return_reversal", "expense", "employee_transaction",
        "attendance", "employee_profile", "product_snapshot", "stock_adjustment", "mobile_stock_adjustment", "mobile_product_creation",
    ]
    payload: dict[str, Any]


class SyncBatch(BaseModel):
    model_config = ConfigDict(extra="forbid")
    events: list[SyncEventInput] = Field(min_length=1, max_length=100)


class MobileStockAdjustmentRequest(BaseModel):
    model_config = ConfigDict(extra="forbid")
    event_id: UUID
    barcode: str = Field(min_length=1, max_length=64)
    quantity_delta: int = Field(ge=-1_000_000, le=1_000_000)
    reason: str = Field(min_length=1, max_length=200)
    occurred_utc: datetime


class MobileStockCommandAck(BaseModel):
    model_config = ConfigDict(extra="forbid")
    result: Literal["applied", "rejected"]
    reason: str = Field(default="", max_length=240)


class MobileProductVariant(BaseModel):
    model_config = ConfigDict(extra="forbid")
    size: str = Field(min_length=1, max_length=20)
    colour: str = Field(min_length=1, max_length=40)
    initial_quantity: int = Field(ge=0, le=1_000_000)
    cost_minor: int | None = Field(default=None, ge=0, le=99_999_999_999)
    selling_minor: int = Field(gt=0, le=99_999_999_999)


class MobileProductCreationRequest(BaseModel):
    model_config = ConfigDict(extra="forbid")
    event_id: UUID
    product_name: str = Field(min_length=1, max_length=120)
    description: str = Field(default="", max_length=2000)
    category: str = Field(min_length=1, max_length=100)
    low_stock_threshold: int = Field(default=0, ge=0, le=1_000_000)
    variants: list[MobileProductVariant] = Field(min_length=1, max_length=20)
    reviewed_by_admin: bool
    occurred_utc: datetime


class ProductImageSuggestionRequest(BaseModel):
    model_config = ConfigDict(extra="forbid")
    purpose: Literal["garment", "invoice"] = "garment"
    image_mime_type: Literal["image/jpeg", "image/png", "image/webp"]
    image_base64: str = Field(min_length=32, max_length=7_000_000)
