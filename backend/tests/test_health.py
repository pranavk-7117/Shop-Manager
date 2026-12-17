from app.main import app
from app.main import health


def test_health_handler_reports_process_liveness() -> None:
    assert health() == {"status": "ok"}
    assert any(getattr(route, "path", None) == "/health" for route in app.routes)
