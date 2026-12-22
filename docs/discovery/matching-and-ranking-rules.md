# FoodLoop Discovery Matching & Deterministic Ranking Rules

FoodLoop ranks discoverable surplus food offers using a deterministic, explainable 100-point scoring model (`OfferDiscoveryRanker`) with no opaque randomness or ML black boxes.

## 1. Eligibility & Visibility Pre-Filter

Before any offer enters ranking:
- Recipient organization must be verified and active (`IRecipientOrganizationGuard`).
- Offer must pass `OfferVisibilityPolicy` (`Published` or `PartiallyReserved`, `AvailableQuantity > 0`, unexpired `ExpiresAtUtc` / `PickupWindowEndUtc` / `BestBeforeUtc`, and `DonorSafetyAttestationConfirmed == true`).
- Dietary/allergen exclusions (`OfferDietaryAndTimeFilter`) never infer allergen-free status from `Unknown` or `NotProvided` disclosures.

## 2. Deterministic Scoring Components (100 Points Total)

When `sortBy=BestMatch`, each eligible offer receives:

1. **Distance (`0–35` pts):** `35 * clamp(1 - (DistanceMeters / MaxRadiusMeters), 0, 1)`. Closer offers score higher; if distance is omitted, a neutral `17.5` pts is assigned.
2. **Urgency (`5–30` pts):** Offers expiring within `2` hours score `30` pts, decaying linearly to `5` pts at `24+` hours remaining.
3. **Capacity Fit (`0–20` pts):** When `recipientCapacityUnits` is provided, offers fitting within capacity (`AvailableQuantity <= capacity`) score up to `20` pts proportional to fill ratio; larger offers requiring partial claims score `10` pts.
4. **Pickup Feasibility (`3–15` pts):** Remaining pickup window `>= 60` min scores `15` pts, `30–59` min scores `10` pts, and `< 30` min scores `3` pts.

## 3. Deterministic Tie-Breaking

Results are ordered by:
1. `MatchScore` descending (rounded to 2 decimal places)
2. `ExpiresAtUtc` ascending
3. `OfferId` ascending
