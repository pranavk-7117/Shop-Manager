-- For a new Supabase project. Only the trusted FastAPI backend accesses these tables.
SET LOCAL search_path = public;
CREATE TABLE IF NOT EXISTS cloud_users (
    id BIGSERIAL PRIMARY KEY,
    store_id UUID NOT NULL,
    username TEXT NOT NULL,
    display_name TEXT NOT NULL,
    role TEXT NOT NULL CHECK (role = 'admin'),
    password_hash TEXT NOT NULL,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (store_id, username)
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_cloud_users_store_username ON cloud_users (store_id, lower(username));

CREATE TABLE IF NOT EXISTS cloud_login_throttles (
    store_id UUID NOT NULL,
    username_key TEXT NOT NULL,
    failure_count INTEGER NOT NULL CHECK (failure_count >= 0),
    window_started_at TIMESTAMPTZ NOT NULL,
    last_failure_at TIMESTAMPTZ NOT NULL,
    locked_until TIMESTAMPTZ NULL,
    PRIMARY KEY(store_id, username_key)
);

CREATE TABLE IF NOT EXISTS cloud_sessions (
    token_hash CHAR(64) PRIMARY KEY,
    user_id BIGINT NOT NULL REFERENCES cloud_users(id) ON DELETE CASCADE,
    expires_at TIMESTAMPTZ NOT NULL,
    revoked_at TIMESTAMPTZ NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_cloud_sessions_user_expiry ON cloud_sessions(user_id, expires_at);

CREATE TABLE IF NOT EXISTS cloud_sync_events (
    id BIGSERIAL PRIMARY KEY,
    store_id UUID NOT NULL,
    event_id UUID NOT NULL,
    entity_type TEXT NOT NULL,
    entity_key TEXT NULL,
    payload JSONB NOT NULL,
    payload_sha256 CHAR(64) NOT NULL,
    received_by BIGINT NOT NULL REFERENCES cloud_users(id),
    occurred_at TIMESTAMPTZ NULL,
    received_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    applied_at TIMESTAMPTZ NULL,
    apply_result TEXT NULL CHECK (apply_result IS NULL OR apply_result IN ('applied','rejected')),
    apply_reason TEXT NOT NULL DEFAULT '',
    UNIQUE (store_id, event_id)
);
CREATE INDEX IF NOT EXISTS ix_cloud_sync_store_type_received ON cloud_sync_events(store_id, entity_type, received_at DESC);
CREATE INDEX IF NOT EXISTS ix_cloud_sync_store_occurred ON cloud_sync_events(store_id, occurred_at DESC);
CREATE INDEX IF NOT EXISTS ix_cloud_sync_pending_mobile_commands ON cloud_sync_events(store_id, received_at) WHERE entity_type IN ('mobile_stock_adjustment','mobile_product_creation') AND applied_at IS NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ix_cloud_sync_entity_key ON cloud_sync_events(store_id, entity_type, entity_key) WHERE entity_key IS NOT NULL;

CREATE TABLE IF NOT EXISTS cloud_audit_events (
    id BIGSERIAL PRIMARY KEY,
    store_id UUID NOT NULL,
    actor_user_id BIGINT NULL REFERENCES cloud_users(id) ON DELETE SET NULL,
    action TEXT NOT NULL,
    details JSONB NOT NULL DEFAULT '{}'::jsonb,
    occurred_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_cloud_audit_store_time ON cloud_audit_events(store_id, occurred_at DESC);

ALTER TABLE public.cloud_users ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON TABLE public.cloud_users FROM PUBLIC, anon, authenticated;
ALTER TABLE public.cloud_login_throttles ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON TABLE public.cloud_login_throttles FROM PUBLIC, anon, authenticated;
ALTER TABLE public.cloud_sessions ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON TABLE public.cloud_sessions FROM PUBLIC, anon, authenticated;
ALTER TABLE public.cloud_sync_events ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON TABLE public.cloud_sync_events FROM PUBLIC, anon, authenticated;
ALTER TABLE public.cloud_audit_events ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON TABLE public.cloud_audit_events FROM PUBLIC, anon, authenticated;
