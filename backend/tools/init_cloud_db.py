from __future__ import annotations

from app.repository import get_repository


def main() -> None:
    repository = get_repository()
    repository.ensure_schema()
    print("Cloud PostgreSQL schema is current.")


if __name__ == "__main__":
    main()
