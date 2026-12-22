# FoodLoop Pilot Food Safety Policy & Configuration Guide

> [!WARNING]
> **Real-Food Operation Blocked Pending Local Review:** FoodLoop is currently configured for **synthetic / pre-pilot verification only**. Real-food surplus redistribution operations **must remain disabled** until local legal counsel, municipal food-safety authorities, and platform governance complete a formal review and sign off on category policies, donor attestation wording, and incident response procedures.

## 1. Platform Non-Certification Boundary

FoodLoop **does not inspect, test, verify, or certify food safety or allergen absence**.

- Public offer payloads (`GET /api/v1/offers/{offerId}/public`) always return `platformCertifiesFoodSafety: false` alongside `nonCertificationNotice`.
- All allergen, storage, preparation, and best-before disclosures are **donor-provided** (`DonorSafetyAttestationConfirmed = true` is required before publication).
- **Allergen & Disclosure Policy**: 14 major allergens (`GET /api/v1/safety/allergens`), `AllergenDisclosureStatus` (`NotProvided`, `UnknownOrMayContainTraces`, `DeclaredPresent`, `DonorDeclaredNoneKnown`), and non-inference rule (`NotProvided` / `UnknownOrMayContainTraces` never imply allergen-free).

## 2. Configurable Safety Validation (`SafetyValidation`)

Configure in `appsettings.json` / environment variables under `SafetyValidation`:

| Option | Default | Purpose |
| --- | --- | --- |
| `RequireDonorSafetyAttestation` | `true` | Blocks publishing unless donor confirms safety attestation. |
| `RequireAllergenInfo` | `true` | Requires donor-provided allergen disclosure. |
| `RequirePreparedTimestampForPreparedMeals` | `true` | Requires `PreparedAtUtc` for `PreparedMeals`. |
| `RequireHandlingNotesForColdChain` | `false` | Optionally requires handling notes for cold-chain categories. |
| `EnforceColdChainStorageForPerishables` | `true` | Requires `Chilled`/`Frozen` storage for cold-chain categories. |
| `MaxPreparedAgeHoursForPreparedMeals` | `24` | Maximum age of prepared meals at publish time (1–168 hours). |
| `MinRemainingShelfLifeMinutesAtPublish` | `30` | Minimum remaining shelf life before `BestBeforeUtc` (0–1440 minutes). |

## 3. Category & Keyword Listing Policies

Administrators configure category-level listing restrictions in the `safety` schema via:

- `GET /api/v1/admin/safety/listing-policies`
- `PUT /api/v1/admin/safety/listing-policies/categories/{categoryCode}`
- `PUT /api/v1/admin/safety/listing-policies/settings`

Key controls:
- `DenyUnconfiguredCategories` (`false` by default in dev; recommended `true` for controlled pilots so only explicitly approved food categories can be published).
- `IsPublishingPermitted` (`true`/`false` per category).
- `BlockedKeywordsCsv` (case-insensitive keyword screening on offer title/description/handling notes, e.g., high-risk unapproved items).
- `RestrictionReason` (recorded and returned to donors when an offer is blocked).

## 4. Private Photo Storage & Access Controls (`Storage`)

- `Storage:Provider`: `"S3"` (production/staging S3-compatible bucket) or `"LocalDev"` (local filesystem outside `wwwroot`).
- `Storage:BlockPublicAcl`: Must remain `true`; public-read ACLs are prohibited.
- Upload validation enforces magic-byte inspection (`JPEG`, `PNG`, `WEBP`), a `5 MiB` maximum file size (`OfferPhotos:MaxFileSizeBytes`), max 5 photos per offer, and active donor organization membership.
- Photo retrieval enforces authentication, draft/non-public visibility isolation, `Cache-Control: private, no-store`, and object-key prefix isolation (`offers/{offerId}/photos/`).

## 5. Traceability Linkage (`ISafetyTraceService`)

- Endpoints under `/api/v1/safety/traces/offers/{offerId}` record only verified linkage events:
  1. `OfferTraceRegistered` (donor offer + optional donor batch reference)
  2. `ClaimLinked` (requires non-empty `ClaimId`)
  3. `CollectionLinked` (requires `ClaimLinked` first)
- Missing stages remain `null`; trace events are append-only and never invented.
