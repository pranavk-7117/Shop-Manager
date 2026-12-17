from __future__ import annotations

import json
import hashlib
import os
from dataclasses import dataclass
from datetime import datetime, timedelta, timezone
from pathlib import Path
from typing import Any
from uuid import UUID

from .security import hash_password, hash_token, issue_token, verify_password


SESSION_HOURS = 12


class EventConflict(Exception):
    """An event ID was reused with different content."""


@dataclass(frozen=True)
class Principal:
    user_id: int
    store_id: str
    username: str
    display_name: str
    role: str = "admin"


class PostgresRepository:
    def __init__(self, database_url: str):
        if not database_url:
            raise ValueError("DATABASE_URL is required.")
        self._database_url = database_url

    def _connect(self):
        import psycopg

        return psycopg.connect(self._database_url)

    def check_ready(self) -> None:
        # Verify table access without fetching business data.
        with self._connect() as conn:
            conn.execute("""SELECT 1 FROM public.cloud_users, public.cloud_sessions,
                public.cloud_login_throttles, public.cloud_sync_events,
                public.cloud_audit_events LIMIT 0""")

    def ensure_schema(self) -> None:
        sql = Path(__file__).with_name("schema.sql").read_text(encoding="utf-8")
        checksum = hashlib.sha256(sql.encode("utf-8")).hexdigest()
        with self._connect() as connection:
            with connection.cursor() as cursor:
                cursor.execute("CREATE TABLE IF NOT EXISTS cloud_schema_migrations(version INTEGER PRIMARY KEY, name TEXT NOT NULL, checksum CHAR(64) NOT NULL, applied_at TIMESTAMPTZ NOT NULL DEFAULT now())")
                cursor.execute("SELECT checksum FROM cloud_schema_migrations WHERE version=1")
                applied = cursor.fetchone()
                if applied is not None:
                    if applied[0].strip() != checksum:
                        raise RuntimeError("Cloud migration 1 has changed after it was applied.")
                    return
                for statement in sql.split(";"):
                    if statement.strip():
                        cursor.execute(statement)
                cursor.execute("INSERT INTO cloud_schema_migrations(version,name,checksum) VALUES (1,'cloud_auth_and_sync_events',%s)", (checksum,))

    def create_admin(self, store_id: UUID, username: str, display_name: str, password: str) -> None:
        encoded = hash_password(password)
        with self._connect() as connection:
            with connection.cursor() as cursor:
                cursor.execute(
                    "INSERT INTO cloud_users(store_id, username, display_name, role, password_hash) VALUES (%s,%s,%s,'admin',%s)",
                    (store_id, username.strip(), display_name.strip(), encoded),
                )

    def login(self, store_id: UUID, username: str, password: str) -> tuple[str, datetime, Principal] | None:
        with self._connect() as connection:
            with connection.cursor() as cursor:
                cursor.execute("SELECT locked_until FROM cloud_login_throttles WHERE store_id=%s AND username_key=lower(%s)", (store_id, username.strip()))
                throttle = cursor.fetchone()
                if throttle is not None and throttle[0] is not None and throttle[0] > datetime.now(timezone.utc):
                    return None
                cursor.execute(
                    "SELECT id, store_id, username, display_name, password_hash FROM cloud_users WHERE store_id=%s AND lower(username)=lower(%s) AND is_active=TRUE",
                    (store_id, username.strip()),
                )
                row = cursor.fetchone()
                if row is None or not verify_password(password, row[4]):
                    cursor.execute(
                        """INSERT INTO cloud_login_throttles(store_id,username_key,failure_count,window_started_at,last_failure_at,locked_until)
VALUES (%s,lower(%s),1,now(),now(),NULL)
ON CONFLICT(store_id,username_key) DO UPDATE SET
failure_count=CASE WHEN cloud_login_throttles.last_failure_at < now()-interval '15 minutes' THEN 1 ELSE cloud_login_throttles.failure_count+1 END,
window_started_at=CASE WHEN cloud_login_throttles.last_failure_at < now()-interval '15 minutes' THEN now() ELSE cloud_login_throttles.window_started_at END,
last_failure_at=now(),
locked_until=CASE WHEN (CASE WHEN cloud_login_throttles.last_failure_at < now()-interval '15 minutes' THEN 1 ELSE cloud_login_throttles.failure_count+1 END) >= 5 THEN now()+interval '15 minutes' ELSE NULL END""",
                        (store_id, username.strip()),
                    )
                    return None
                cursor.execute("DELETE FROM cloud_login_throttles WHERE store_id=%s AND username_key=lower(%s)", (store_id, username.strip()))
                token = issue_token()
                expires = datetime.now(timezone.utc) + timedelta(hours=SESSION_HOURS)
                cursor.execute(
                    "INSERT INTO cloud_sessions(token_hash,user_id,expires_at) VALUES (%s,%s,%s)",
                    (hash_token(token), row[0], expires),
                )
                cursor.execute(
                    "INSERT INTO cloud_audit_events(store_id,actor_user_id,action,details) VALUES (%s,%s,'login',%s::jsonb)",
                    (row[1], row[0], json.dumps({"username": row[2]})),
                )
                return token, expires, Principal(row[0], str(row[1]), row[2], row[3])

    def resolve_token(self, token: str) -> Principal | None:
        with self._connect() as connection:
            with connection.cursor() as cursor:
                cursor.execute(
                    """SELECT u.id,u.store_id,u.username,u.display_name
FROM cloud_sessions s JOIN cloud_users u ON u.id=s.user_id
WHERE s.token_hash=%s AND s.revoked_at IS NULL AND s.expires_at > now() AND u.is_active=TRUE""",
                    (hash_token(token),),
                )
                row = cursor.fetchone()
                return None if row is None else Principal(row[0], str(row[1]), row[2], row[3])

    def logout(self, token: str) -> None:
        with self._connect() as connection:
            with connection.cursor() as cursor:
                cursor.execute("UPDATE cloud_sessions SET revoked_at=now() WHERE token_hash=%s AND revoked_at IS NULL", (hash_token(token),))

    def ingest_events(self, principal: Principal, events: list[tuple[Any, str, str]]) -> list[str]:
        acknowledged: list[str] = []
        with self._connect() as connection:
            with connection.cursor() as cursor:
                for event, canonical, digest in events:
                    entity_key = event.payload.get("billNumber") if event.entity_type == "sale" else event.payload.get("returnNumber") if event.entity_type in {"return", "return_reversal"} else None
                    # Concurrent retries can collide on either the event or bill/return
                    # index. Check the winning row in a fresh READ COMMITTED snapshot.
                    cursor.execute(
                        """INSERT INTO cloud_sync_events(store_id,event_id,entity_type,entity_key,payload,payload_sha256,received_by,occurred_at)
VALUES (%s,%s,%s,%s,%s::jsonb,%s,%s,%s) ON CONFLICT DO NOTHING RETURNING event_id""",
                        (principal.store_id, event.event_id, event.entity_type, entity_key, canonical, digest, principal.user_id, _event_time(event.payload)),
                    )
                    inserted = cursor.fetchone()
                    if inserted is None:
                        cursor.execute("SELECT payload_sha256, entity_type FROM cloud_sync_events WHERE store_id=%s AND event_id=%s", (principal.store_id, event.event_id))
                        existing = cursor.fetchone()
                        if existing is None or existing[0].strip() != digest or existing[1] != event.entity_type:
                            raise EventConflict(str(event.event_id))
                    acknowledged.append(str(event.event_id))
                cursor.execute(
                    "INSERT INTO cloud_audit_events(store_id,actor_user_id,action,details) VALUES (%s,%s,'sync_batch_received',%s::jsonb)",
                    (principal.store_id, principal.user_id, json.dumps({"count": len(events)})),
                )
        return acknowledged

    def list_events(self, store_id: str, entity_type: str, limit: int, start: datetime | None = None, end: datetime | None = None) -> list[dict[str, Any]]:
        return list(self.iter_events(store_id, entity_type, start, end, limit))

    def iter_events(self, store_id: str, entity_type: str, start: datetime | None = None,
                    end: datetime | None = None, limit: int | None = None, *, exclude_reversed: bool = False):
        clauses = ["store_id=%s", "entity_type=%s"]
        if exclude_reversed and entity_type == "return":
            # Filter only the original by date. A later reversal also cancels it.
            clauses.append("""NOT EXISTS (
                SELECT 1 FROM cloud_sync_events AS reversal
                WHERE reversal.store_id = cloud_sync_events.store_id
                  AND reversal.entity_type = 'return_reversal'
                  AND reversal.entity_key = cloud_sync_events.entity_key
            )""")
        values: list[Any] = [store_id, entity_type]
        if start is not None:
            clauses.append("occurred_at >= %s")
            values.append(start)
        if end is not None:
            clauses.append("occurred_at < %s")
            values.append(end)
        values.append(limit)
        with self._connect() as connection:
            with connection.cursor(name="report_events") as cursor:
                cursor.itersize = 256
                cursor.execute(
                    "SELECT event_id,entity_type,payload,received_at FROM cloud_sync_events WHERE " + " AND ".join(clauses) + " ORDER BY occurred_at DESC NULLS LAST, received_at DESC LIMIT %s",
                    values,
                )
                for row in cursor:
                    yield {"eventId": str(row[0]), "entityType": row[1], "payload": row[2], "receivedAt": row[3].isoformat()}

    def sync_status(self, store_id: str) -> dict[str, Any]:
        with self._connect() as connection:
            with connection.cursor() as cursor:
                cursor.execute("SELECT entity_type,COUNT(*),MAX(received_at) FROM cloud_sync_events WHERE store_id=%s GROUP BY entity_type ORDER BY entity_type", (store_id,))
                rows = cursor.fetchall()
        counts = {row[0]: row[1] for row in rows}
        latest = {row[0]: row[2].isoformat() if row[2] else None for row in rows}
        received = [row[2] for row in rows if row[2] is not None]
        newest = max(received).isoformat() if received else None
        return {"accepted_event_counts": counts, "latest_received_by_type": latest, "last_received_at": newest}

    def list_mobile_stock_commands(self, store_id: str, limit: int) -> list[dict[str, Any]]:
        with self._connect() as connection:
            with connection.cursor() as cursor:
                cursor.execute("SELECT event_id,entity_type,payload,received_at FROM cloud_sync_events WHERE store_id=%s AND entity_type IN ('mobile_stock_adjustment','mobile_product_creation') AND applied_at IS NULL ORDER BY received_at,event_id LIMIT %s", (store_id, limit))
                return [{"eventId": str(row[0]), "entityType": row[1], "payload": row[2], "receivedAt": row[3].isoformat()} for row in cursor.fetchall()]

    def acknowledge_mobile_stock_command(self, store_id: str, event_id: UUID, result: str, reason: str, actor_user_id: int) -> bool:
        with self._connect() as connection:
            with connection.cursor() as cursor:
                cursor.execute("UPDATE cloud_sync_events SET applied_at=now(),apply_result=%s,apply_reason=%s WHERE store_id=%s AND event_id=%s AND entity_type IN ('mobile_stock_adjustment','mobile_product_creation') AND applied_at IS NULL RETURNING event_id", (result, reason, store_id, event_id))
                updated = cursor.fetchone()
                if updated is None:
                    cursor.execute("SELECT apply_result,apply_reason FROM cloud_sync_events WHERE store_id=%s AND event_id=%s AND entity_type IN ('mobile_stock_adjustment','mobile_product_creation')", (store_id, event_id))
                    existing = cursor.fetchone()
                    return existing is not None and existing[0] == result and existing[1] == reason
                cursor.execute("INSERT INTO cloud_audit_events(store_id,actor_user_id,action,details) VALUES (%s,%s,'mobile_command_completed',%s::jsonb)", (store_id, actor_user_id, json.dumps({"event_id": str(event_id), "result": result, "reason": reason})))
                return True

    def mobile_command_status(self, store_id: str, event_id: UUID) -> dict[str, Any] | None:
        with self._connect() as connection:
            with connection.cursor() as cursor:
                cursor.execute("SELECT entity_type,applied_at,apply_result,apply_reason FROM cloud_sync_events WHERE store_id=%s AND event_id=%s AND entity_type IN ('mobile_stock_adjustment','mobile_product_creation')", (store_id, event_id))
                row = cursor.fetchone()
        if row is None:
            return None
        return {"event_id": str(event_id), "command_type": row[0], "status": row[2] if row[1] is not None else "pending_pc_application", "reason": row[3] or ""}


def get_repository() -> PostgresRepository:
    database_url = os.environ.get("DATABASE_URL")
    if not database_url:
        raise RuntimeError("Cloud API is not configured. Set DATABASE_URL to a PostgreSQL connection string.")
    return PostgresRepository(database_url)


def _event_time(payload: dict[str, Any]) -> datetime | None:
    value = payload.get("createdUtc") or payload.get("occurredUtc")
    if not isinstance(value, str):
        return None
    try:
        parsed = datetime.fromisoformat(value.replace("Z", "+00:00"))
        return parsed if parsed.tzinfo is not None else parsed.replace(tzinfo=timezone.utc)
    except ValueError:
        return None


class MemoryRepository:
    """Deterministic isolated store for API tests; production uses PostgreSQL."""

    def __init__(self):
        self.users: dict[str, dict[str, Any]] = {}
        self.sessions: dict[str, tuple[Principal, datetime]] = {}
        self.events: dict[tuple[str, str], tuple[str, dict[str, Any], str]] = {}
        self.login_throttles: dict[tuple[str, str], tuple[int, datetime, datetime | None]] = {}
        self.mobile_stock_command_results: dict[tuple[str, str], tuple[str, str]] = {}

    def add_admin(self, store_id: UUID, username: str, display_name: str, password: str) -> None:
        self.users[(str(store_id), username.lower())] = {"store": str(store_id), "name": display_name, "hash": hash_password(password), "id": len(self.users) + 1}

    def login(self, store_id: UUID, username: str, password: str) -> tuple[str, datetime, Principal] | None:
        key = (str(store_id), username.strip().lower())
        now = datetime.now(timezone.utc)
        throttle = self.login_throttles.get(key)
        if throttle is not None and throttle[2] is not None and throttle[2] > now:
            return None
        row = self.users.get(key)
        if row is None or not verify_password(password, row["hash"]):
            failures, window, locked = (0, now, None) if throttle is None or throttle[1] < now - timedelta(minutes=15) else throttle
            failures += 1
            locked = now + timedelta(minutes=15) if failures >= 5 else None
            self.login_throttles[key] = (failures, window, locked)
            return None
        self.login_throttles.pop(key, None)
        token = issue_token()
        expires = datetime.now(timezone.utc) + timedelta(hours=SESSION_HOURS)
        principal = Principal(row["id"], row["store"], username.strip(), row["name"])
        self.sessions[hash_token(token)] = (principal, expires)
        return token, expires, principal

    def resolve_token(self, token: str) -> Principal | None:
        session = self.sessions.get(hash_token(token))
        if session is None or session[1] <= datetime.now(timezone.utc):
            return None
        return session[0]

    def logout(self, token: str) -> None:
        self.sessions.pop(hash_token(token), None)

    def ingest_events(self, principal: Principal, events: list[tuple[Any, str, str]]) -> list[str]:
        for event, _canonical, digest in events:
            existing = self.events.get((principal.store_id, str(event.event_id)))
            if existing is not None and (existing[0] != digest or existing[2] != event.entity_type):
                raise EventConflict(str(event.event_id))
            business_key = event.payload.get("billNumber") if event.entity_type == "sale" else event.payload.get("returnNumber") if event.entity_type in {"return", "return_reversal"} else None
            if business_key is not None:
                for (store_id, other_id), (_other_digest, other_payload, other_type) in self.events.items():
                    other_key = other_payload.get("billNumber") if other_type == "sale" else other_payload.get("returnNumber") if other_type in {"return", "return_reversal"} else None
                    if store_id == principal.store_id and other_type == event.entity_type and other_key == business_key and other_id != str(event.event_id):
                        raise EventConflict(str(event.event_id))
        acknowledged: list[str] = []
        for event, canonical, digest in events:
            event_id = str(event.event_id)
            self.events.setdefault((principal.store_id, event_id), (digest, event.payload, event.entity_type))
            acknowledged.append(event_id)
        return acknowledged

    def list_events(self, store_id: str, entity_type: str, limit: int, start: datetime | None = None, end: datetime | None = None) -> list[dict[str, Any]]:
        return list(self.iter_events(store_id, entity_type, start, end, limit))

    def iter_events(self, store_id: str, entity_type: str, start: datetime | None = None,
                    end: datetime | None = None, limit: int | None = None, *, exclude_reversed: bool = False):
        selected = []
        reversed_numbers = set()
        if exclude_reversed and entity_type == "return":
            reversed_numbers = {
                payload["returnNumber"] for (owner, _), (_, payload, kind) in self.events.items()
                if owner == store_id and kind == "return_reversal"
            }
        for (event_store, event_id), (digest, payload, kind) in self.events.items():
            if event_store != store_id or kind != entity_type:
                continue
            if payload.get("returnNumber") in reversed_numbers:
                continue
            when = _event_time(payload)
            if start and (when is None or when < start):
                continue
            if end and (when is None or when >= end):
                continue
            selected.append({"eventId": event_id, "entityType": kind, "payload": payload, "receivedAt": "test"})
        yield from reversed(selected if limit is None else selected[-limit:])

    def sync_status(self, store_id: str) -> dict[str, Any]:
        grouped: dict[str, list[dict[str, Any]]] = {}
        for (event_store, event_id), (_digest, payload, kind) in self.events.items():
            if event_store != store_id:
                continue
            grouped.setdefault(kind, []).append({"eventId": event_id, "receivedAt": "test", "payload": payload})
        counts = {kind: len(items) for kind, items in grouped.items()}
        latest = {kind: "test" for kind in grouped}
        return {"accepted_event_counts": counts, "latest_received_by_type": latest, "last_received_at": "test" if grouped else None}

    def list_mobile_stock_commands(self, store_id: str, limit: int) -> list[dict[str, Any]]:
        rows = []
        for (event_store, event_id), (_digest, payload, kind) in self.events.items():
            if event_store == store_id and kind in {"mobile_stock_adjustment", "mobile_product_creation"} and (event_store, event_id) not in self.mobile_stock_command_results:
                rows.append({"eventId": event_id, "entityType": kind, "payload": payload, "receivedAt": "test"})
        return rows[:limit]

    def acknowledge_mobile_stock_command(self, store_id: str, event_id: UUID, result: str, reason: str, actor_user_id: int) -> bool:
        key = (store_id, str(event_id))
        if key in self.mobile_stock_command_results:
            return self.mobile_stock_command_results[key] == (result, reason)
        event = self.events.get(key)
        if event is None or event[2] not in {"mobile_stock_adjustment", "mobile_product_creation"}:
            return False
        self.mobile_stock_command_results[key] = (result, reason)
        return True

    def mobile_command_status(self, store_id: str, event_id: UUID) -> dict[str, Any] | None:
        key = (store_id, str(event_id))
        event = self.events.get(key)
        if event is None or event[2] not in {"mobile_stock_adjustment", "mobile_product_creation"}:
            return None
        result = self.mobile_stock_command_results.get(key)
        return {"event_id": str(event_id), "command_type": event[2], "status": result[0] if result else "pending_pc_application", "reason": result[1] if result else ""}
