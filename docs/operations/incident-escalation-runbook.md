# FoodLoop Incident Escalation & Moderation Operating Notes

## 1. Scope & Safety Principles

- FoodLoop is a surplus food coordination platform and **never certifies food safety** (`FL-NFR-010` / SRS disclaimer).
- All moderation actions, evidence attachments, and policy updates are **append-only audited** with actor account ID, UTC timestamp, and mandatory reason.
- Private evidence files are stored in isolated private object storage (`IPrivateObjectStorage`), never served from public web roots, and downloaded only with `X-Content-Type-Options: nosniff` by the reporter or an `Administrator`.

## 2. Severity Classification & Triage SLA

| Severity | Issue Types | Initial Triage | Immediate Containment |
| --- | --- | --- | --- |
| **SEV-1 (Safety Hazard)** | `UnsafeFood`, contaminated/spoiled batch | <= 15 minutes | `POST /api/v1/admin/issues/{id}/hide-offer` (`RemovedByModeration` + automatic release of uncollected reservations) |
| **SEV-2 (Abuse / Fraud)** | `SuspiciousActivity`, `HarassmentOrAbuse` | <= 1 hour | `POST /api/v1/admin/organizations/{id}/flag` or `POST /api/v1/admin/issues/{id}/suspend-organization` |
| **SEV-3 (Handover Dispute)** | `NoShow`, `QuantityMismatch`, `PackagingDamage` | <= 4 hours | Inspect pickup & claim audit records; transition issue via `UnderReview` -> `ActionTaken` -> `Resolved` |
| **SEV-4 (Listing Quality)** | `InaccurateListing`, `Other` | <= 24 hours | Request donor update or hide offer; close with documented `ResolutionReason` |

## 3. Escalation & Resolution Workflow

1. **Queue Intake**: Administrators monitor `GET /api/v1/admin/issues?status=Open` and prioritize `UnsafeFood` reports first.
2. **Evidence Review**: Inspect `GET /api/v1/admin/issues/{issueId}` and download private evidence via `GET /api/v1/issues/{issueId}/evidence/{evidenceId}`.
3. **Transition to Review**: `POST /api/v1/admin/issues/{issueId}/transition` with `{ "targetStatus": "UnderReview" }`.
4. **Containment Actions**:
   - **Remove Offer**: `POST /api/v1/admin/issues/{issueId}/hide-offer` transitions the offer to `RemovedByModeration`, blocks discovery and new claims, and releases uncollected reservations.
   - **Flag Organization**: `POST /api/v1/admin/organizations/{orgId}/flag` marks the organization for elevated review.
   - **Suspend Organization**: `POST /api/v1/admin/issues/{issueId}/suspend-organization` revokes marketplace eligibility (blocking `PublishOffers` and `ClaimOffers`).
5. **Closure**: Transition to `Resolved` or `Dismissed` with a mandatory `ResolutionReason`. Terminal states (`Resolved`, `Dismissed`) are immutable.
6. **Remediation & Reinstatement**: Only after verified corrective action, an administrator may reinstate via `POST /api/v1/admin/organizations/{orgId}/reinstate` and clear flags via `POST /api/v1/admin/organizations/{orgId}/clear-flag`.
