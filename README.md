# FoodLoop

**Smart Surplus Food Redistribution Platform**

## Overview

FoodLoop is an enterprise-grade smart surplus food redistribution platform designed to connect food donors (restaurants, supermarkets, bakeries, and event organizers) with verified charities, food banks, and community recipients. By leveraging geospatial matching, real-time inventory tracking, and structured logistics workflows, FoodLoop reduces preventable food waste while improving food security.

## Project Objectives

- **Minimize Food Waste:** Enable rapid listing, discovery, and claiming of surplus food before expiration.
- **Geospatial Matching:** Match surplus food donations with nearby recipients and collection volunteers using spatial queries.
- **Traceability & Safety:** Enforce food safety metadata, handling windows, and audit trails across every redistribution lifecycle.
- **Reliability & Scale:** Build a modular, maintainable, and testable backend architecture ready for high-throughput operations and future client integrations.

## Planned Technology Stack

| Layer | Technology |
| --- | --- |
| **Backend Framework** | ASP.NET Core Web API (.NET 10 LTS) |
| **Language** | C# |
| **Database** | PostgreSQL + PostGIS (Geospatial Extensions) |
| **ORM / Data Access** | Entity Framework Core 10 |
| **Default Branch** | `main` |

## Planned Project Architecture

FoodLoop will follow a clean, layered enterprise architecture designed for separation of concerns, domain clarity, and long-term maintainability:

- **API Layer:** ASP.NET Core Web API endpoints, request/response contracts, validation, authentication/authorization, and OpenAPI documentation.
- **Application Layer:** Use cases, business workflows, DTOs, and service abstractions.
- **Domain Layer:** Core entities, value objects, domain rules, and geospatial domain primitives.
- **Infrastructure Layer:** Entity Framework Core 10 persistence, PostgreSQL + PostGIS spatial configurations, external integrations, and background processing.
- **Testing & Quality:** Unit tests, integration tests, and automated CI/CD verification introduced in subsequent feature pull requests.

## Current Development Status

**Current Status:** Initial repository bootstrap (Feature 00)

This repository currently contains only the baseline repository configuration and documentation. Application code, solution projects, database migrations, containerization, and CI/CD pipelines will be introduced incrementally through dedicated feature branches and pull requests.
