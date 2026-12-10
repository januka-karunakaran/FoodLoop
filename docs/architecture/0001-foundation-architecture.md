# ADR 0001: Repository Inventory and Foundation Architecture Baseline

- **Status:** Accepted
- **Date:** 2026-12-10
- **Task:** F01-001
- **Requirements:** Engineering foundation; FL-NFR-007, FL-NFR-009, FL-NFR-011

## 1. Repository Inventory (Baseline)

At the start of Feature 01, the repository (`main` at `c0bbcfa28fae9792a5d53632c25de5eb0d7f4a11`) contains only the initial bootstrap artifacts:

- `README.md` — Project overview, objectives, planned stack, and bootstrap status.
- `.gitignore` — Exclusions for .NET, Node.js, IDEs, secrets, local database data, logs, and local-only files.
- `.editorconfig` — Formatting and coding conventions for C#, JSON, YAML, Markdown, and web files.

No application code, `.NET` solution/projects, database migrations, frontend scaffolding, Docker Compose definitions, or CI/CD workflows existed prior to this increment.

## 2. Technology Stack Decisions

- **Backend Runtime & Framework:** ASP.NET Core Web API on **.NET 10 LTS** (C#).
- **Primary Database:** **PostgreSQL** with **PostGIS** geospatial extensions.
- **ORM / Migrations:** **Entity Framework Core 10** (`Npgsql.EntityFrameworkCore.PostgreSQL` + NetTopologySuite).
- **Authentication & Authorization:** ASP.NET Core Identity with JWT access tokens, revocable refresh tokens, and role/organization-scoped authorization.
- **Validation & API Contracts:** FluentValidation, API versioning, RFC 9457 `ProblemDetails`, and OpenAPI.
- **Background Processing & Real-Time:** Hangfire (durable jobs, expiry, notifications) and SignalR (real-time scoped updates).
- **Caching & Object Storage:** Redis (where justified, never as sole inventory lock) and S3-compatible object storage (offer photos & verification evidence).
- **Web Client (Planned F13–F15):** React + TypeScript + Vite responsive web application.
- **Testing & Verification:** xUnit, `WebApplicationFactory`, and Testcontainers (real PostgreSQL/PostGIS).

## 3. Modular Monolith Boundaries

FoodLoop is structured as a **modular monolith** with explicit domain/module boundaries inside a single deployable backend solution (`FoodLoop.sln`):

| Module | Responsibility |
| --- | --- |
| `SharedKernel` / `BuildingBlocks` | Common primitives, injectable clock (`TimeProvider`), domain events, result/error abstractions, pagination, and outbox/audit contracts. |
| `Identity` | User accounts, email verification, login/logout, password reset, JWT/refresh token lifecycle, and session revocation. |
| `Organizations` | Donor/Recipient/Admin organization onboarding, verification evidence, approval/suspension workflows, and staff/collector membership. |
| `Offers` | Surplus food offer creation, lifecycle, quantities, units, preparation/use-by metadata, and cancellation. |
| `Safety` | Food safety metadata, allergen declarations, storage conditions, prohibited-item rules, and S3-compatible photo/document storage. |
| `Discovery` | PostGIS geospatial indexing, radius/bounding-box search, eligibility filtering, and privacy-safe location projection. |
| `Claims` | Atomic inventory reservation (authoritative PostgreSQL transactions), idempotency keys, donor approval, expiry, and release. |
| `Pickup` | Collector assignment, dual-party hashed one-time handover codes, pickup confirmation, and completion state. |
| `Moderation` | Issue reporting, dispute handling, admin moderation actions, and category/policy management. |
| `Notifications` | Notification preferences, durable outbox/Hangfire dispatch, SignalR hubs, and provider-safe fallback. |
| `Reporting` | Donation history, audit trail queries, and transparent impact metrics (with unit separation). |

## 4. Planned Build & Verification Entrypoints

- **Backend Solution (introduced in F01-002):** `FoodLoop.sln` at repository root, with `src/` for host/modules and `tests/` for unit & integration suites.
- **Build & Test Commands:**
  - `dotnet restore FoodLoop.sln`
  - `dotnet build FoodLoop.sln -c Release --no-restore`
  - `dotnet test FoodLoop.sln -c Release --no-build`
- **CI/CD Entrypoint:** `.github/workflows/ci.yml` triggered on pull requests targeting `main` and stacked `feat/**` branches, as well as pushes to `main`.
