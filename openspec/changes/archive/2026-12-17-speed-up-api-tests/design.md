# Design

## Context

Each API test creates a `MarshalApiFactory` (`WebApplicationFactory<Program>`) with its own temporary directories. `MarshalStartup.StartingAsync` runs `DatabaseInitializer`, which migrates and seeds the instance owner.

A heap dump taken during a run had 17 hosts shut down and all 19 factories alive. The path from the timer queue to a finished host was:

```
TimerQueue -> TimerAwaitable -> DefaultPartitionedRateLimiter (timer loop)
  -> partition function -> RateLimitingMiddleware -> request pipeline -> host -> factory
```

`RateLimitingMiddleware` creates the limiter from the policies and is not disposable, so the loop never ends. In production there is one host per process and this does no harm.

## Goals / Non-Goals

**Goals:** the whole API suite runs in one process within 3 GB and two CPU cores; tests stay isolated; webhook behavior stays the same.

**Non-Goals:** see the proposal.

## Decisions

### Copy a migrated template database

`MigratedDatabase` (test project) migrates one SQLite file per process on first use, checkpoints the write-ahead log and closes it. `MarshalApiFactory` copies the file to `<data>/marshal.db` before the host's own startup work. `DatabaseInitializer` then finds nothing pending and only seeds the owner, so owner settings per test keep working.

The copy happens in a hosted service placed first in the service collection, not in the factory's constructor: `ConfigurationStageTests` checks that a failed configuration stage never creates the database file, and that stage runs before hosted services start.

`MarshalApiFactory.EmptyDatabase` turns the copy off for the test of the migrating start.

Alternatives: `EnsureCreated` (as `TestDatabase` does) skips SQL that exists only in migrations and is not faster than a file copy. An in-memory database does not fit code that opens several connections and copies files.

### Own the webhook limiter in the container

`HookRateLimiter` (singleton, `IDisposable`) wraps a `PartitionedRateLimiter<string>` with one fixed window per token id. `POST /hooks/{source}` calls it in an endpoint filter. The container disposes it with the host, which ends the timer loop. `UseRateLimiter` and `AddRateLimiter` go away; the webhook endpoint was their only user.

The filter runs after authorization, like the middleware did, and before the handler reads the body. It returns the same problem (`webhook.rate_limited`, 429).

Alternative: disposing the middleware's limiter from the test factory through reflection. It depends on private fields and hides the cause.

### New interfaces and tools

No new interface: `HookRateLimiter` is an internal detail of one endpoint with no second implementation in sight. No new model-facing tool.

## Risks / Trade-offs

- [Another reference also keeps hosts alive] → the garbage collection test fails until every one is gone; the full run is measured.
- [The template hides a broken migration] → `DatabaseInitializerTests` and the empty-database API test still run the migrations.
- [Garbage collection tests can be flaky] → it checks several disposed hosts and collects repeatedly before it fails.

## Migration Plan

None. Reverting the commits restores the old behavior.

## Results

Measured on the 4-core, 8 GB devbox.

| | Before | After |
|---|---|---|
| Whole suite in one process | `OutOfMemoryException` at a 5 GB cap, unfinished after 26 minutes | 664 tests pass in 691 s |
| Peak memory | above 5 GB | 808 MB (capped at 3 GB and two CPU cores) |
| Six separate batches, three threads | 658 tests in about 810 s | not needed |
