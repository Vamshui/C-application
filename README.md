# C# Shop

A demo online store written entirely in C#: a Blazor Server website, an ASP.NET Core API and a PostgreSQL database.

| Service  | Tech                              | Port           |
|----------|-----------------------------------|----------------|
| frontend | Blazor Server (`web/`)            | 8088 (host)    |
| api      | ASP.NET Core 8 + Dapper + Npgsql  | 4000 (private) |
| db       | postgres:17-alpine                | 5432 (private) |

The API reads `DATABASE_URL` (e.g. `postgres://postgres:postgres@db:5432/appdb`), creates the schema on startup and seeds demo data (users, 16 products, 45 past orders).

## Run

```
docker compose up --build
```

Open http://localhost:8088.

## Demo accounts

| Role     | Email            | Password   |
|----------|------------------|------------|
| Admin    | admin@shop.com   | admin123   |
| Customer | demo@shop.com    | demo123    |

## Features

- Register / login (PBKDF2 password hashing, bearer session tokens)
- Product search, category filter and sorting
- Cart, checkout with stock validation in a DB transaction, order history
- Admin dashboard: revenue chart, sales by category, top products, low stock
- Admin product management (add / edit / delete) and order status updates

## API

- `POST /api/auth/register`, `POST /api/auth/login`, `GET /api/auth/me`
- `GET /api/products?q=&category=&sort=`, `GET /api/products/categories`
- `POST|PUT|DELETE /api/products` (admin)
- `POST /api/orders`, `GET /api/orders` (current user)
- `GET /api/admin/orders`, `PUT /api/admin/orders/{id}/status`, `GET /api/admin/stats` (admin)
- `GET /health`
