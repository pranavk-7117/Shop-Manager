from .repository import get_repository


def main() -> None:
    get_repository().ensure_schema()
    print("Cloud PostgreSQL schema is current.")


if __name__ == "__main__":
    main()
