from app.main import app
from app.main import health


def test_health_handler_reports_process_liveness() -> None:
    assert health() == {"status": "ok"}
    assert any(getattr(route, "path", None) == "/health" for route in app.routes)


def test_ready_requires_database(monkeypatch):
    from fastapi.testclient import TestClient
    monkeypatch.delenv("DATABASE_URL", raising=False)
    monkeypatch.delattr(app.state, "repository_factory", raising=False)
    with TestClient(app) as client:
        assert client.get("/ready").status_code == 503
        assert client.get("/health").status_code == 200
