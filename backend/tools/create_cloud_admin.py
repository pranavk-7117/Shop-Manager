from __future__ import annotations

import getpass
from uuid import UUID, uuid4

from app.repository import get_repository


def main() -> None:
    repository = get_repository()
    raw_store_id = input("Store ID (blank creates a new store ID): ").strip()
    store_id = UUID(raw_store_id) if raw_store_id else uuid4()
    username = input("Admin username: ").strip()
    display_name = input("Admin display name: ").strip()
    if not username or not display_name:
        raise SystemExit("Username and display name are required.")
    password = getpass.getpass("Password (10+ characters): ")
    confirmation = getpass.getpass("Confirm password: ")
    if password != confirmation:
        raise SystemExit("Passwords did not match.")
    repository.create_admin(store_id, username, display_name, password)
    print("Cloud admin created for store " + str(store_id))


if __name__ == "__main__":
    main()
