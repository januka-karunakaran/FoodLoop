# FoodLoop Pilot Geospatial Discovery Performance & Query-Plan Scenario

## 1. Defined Pilot Benchmark Scenario

- **Dataset:** `250` synthetic published surplus food offers distributed across the Colombo/Gampaha/Kandy corridor in `offers.food_offers` (`geography(point)` SRID `4326`).
- **Spatial Index:** `ix_food_offers_pickup_location_gist` (`USING gist ("PickupLocation")`) on `offers.food_offers`, plus `ix_recipient_service_areas_center_gist` and `ix_recipient_service_areas_polygon_gist` on `discovery.recipient_service_areas`.
- **Query Workload:** `30` authenticated `GET /api/v1/discovery/offers` requests with `latitude=6.9271`, `longitude=79.8612`, `radiusMeters=10000`, `sortBy=BestMatch`, `page=1`, `pageSize=20`.

## 2. Verification & SLA Targets

- **Query Plan Gate:** `EXPLAIN (ANALYZE)` on `ST_DWithin("PickupLocation", origin, 10000)` confirms index scan capability via `ix_food_offers_pickup_location_gist`.
- **Latency Target:** `p95 <= 500 ms` in dedicated staging/production environments (and `< 1000 ms` upper bound on shared CI Testcontainers runners).
- **Measurement Test:** `DiscoveryPerformanceIntegrationTests.DiscoveryEndpoint_UsesSpatialIndex_AndMeetsPilotP95Latency` executes this scenario in CI and records the observed `p95` latency.
