# Test Plan - Lozef Message Catalog Service

## Overview
Three test projects covering different layers:
- **UnitTests**: Pure domain logic, value objects, entities, use cases (fast, no infrastructure)
- **IntegrationTests**: Real infrastructure via Testcontainers (PostgreSQL, MongoDB, RabbitMQ)
- **ContractTests**: API contract verification (OpenAPI spec, request/response shapes)

---

## 1. UnitTests (`LozefMessageCatalogService.UnitTests`)

### 1.1 Domain Layer Tests
**Location:** `tests/LozefMessageCatalogService.UnitTests/Domain/`

| Test File | Coverage |
|-----------|----------|
| `ContactTests.cs` | Contact creation, status transitions, classification, versioning, concurrency |
| `DepartmentTests.cs` | Department creation, categories, work items |
| `DispatchTests.cs` | Dispatch creation, status, versioning |
| `ProcessingOperationTests.cs` | Operation lifecycle: create, claim, renew, record attempt, complete, suspend, fail, fencing |
| `ReviewTests.cs` | Review creation, validation |
| `RecoveryRequestTests.cs` | Recovery request creation, validation |
| `CatalogEventTests.cs` | Event creation, payload serialization |
| `DomainPrimitivesTests.cs` | Text, ContactStatus, Priority, ProcessingStage, ProcessingStatus |
| `ContactIdTests.cs` | Protocol generation, parsing |

### 1.2 Application Layer Tests
**Location:** `tests/LozefMessageCatalogService.UnitTests/Application/`

| Test File | Coverage |
|-----------|----------|
| `ReceiveContactTests.cs` | Idempotency, validation, event emission |
| `ClassifyContactTests.cs` | Auto-route vs pending review, policy evaluation |
| `ReviewContactTests.cs` | Concurrency (If-Match), idempotency (OperationId), authorization |
| `ReprocessContactTests.cs` | Failed state transition, idempotency |
| `GetCatalogTests.cs` | Filtering, pagination, cursor encoding/decoding |
| `GetContactHistoryTests.cs` | History pagination, gap detection |
| `ClassificationPolicyTests.cs` | Automatic vs manual routing rules |
| `HumanReviewPolicyTests.cs` | Review validation rules |

### 1.3 Core.Utils Tests
**Location:** `tests/LozefMessageCatalogService.UnitTests/Utils/`

| Test File | Coverage |
|-----------|----------|
| `JsonParserTests.cs` | Safe parsing, error handling |
| `ConfigurationExtensionsTests.cs` | GetValueOrDefault, connection strings |

### 1.4 Test Utilities
**Location:** `tests/LozefMessageCatalogService.UnitTests/Common/`

- `TestDataBuilder.cs` - Fluent builders for domain objects
- `MockRepositories.cs` - In-memory repository implementations
- `TestClock.cs` - Controllable clock for time-dependent tests

---

## 2. IntegrationTests (`LozefMessageCatalogService.IntegrationTests`)

### 2.1 Infrastructure Tests
**Location:** `tests/LozefMessageCatalogService.IntegrationTests/Infrastructure/`

| Test File | Coverage |
|-----------|----------|
| `PostgreSQL/ContactRepositoryTests.cs` | CRUD, optimistic concurrency, identity lookup |
| `PostgreSQL/DepartmentRepositoryTests.cs` | CRUD, category management |
| `PostgreSQL/DispatchRepositoryTests.cs` | CRUD, versioning |
| `PostgreSQL/ProcessingOperationRepositoryTests.cs` | Lease management, expired leases, due operations |
| `PostgreSQL/EventHandoffStoreTests.cs` | Claim batch, mark transferred, reschedule, purge |
| `PostgreSQL/TransportReceiptStoreTests.cs` | Receipt recording, deduplication |
| `PostgreSQL/UnitOfWorkTests.cs` | Transaction commit/rollback, isolation |
| `MongoDB/MongoEventOutboxTests.cs` | Upsert, claim batch, mark handed off, reschedule, purge |
| `MongoDB/MongoEventHistoryTests.cs` | History pagination, gap detection |
| `Messaging/InProcessEventBusTests.cs` | Event publishing, handler invocation |
| `Security/IdentityProviderTests.cs` | JWT parsing, dev scheme, claims extraction |

### 2.2 End-to-End API Tests
**Location:** `tests/LozefMessageCatalogService.IntegrationTests/Api/`

| Test File | Coverage |
|-----------|----------|
| `ContactsApiTests.cs` | POST/GET contacts, filtering, pagination, ETag, history |
| `DepartmentsApiTests.cs` | Work items, department scoping |
| `ReviewApiTests.cs` | Review flow with concurrency control |
| `ReprocessApiTests.cs` | Reprocess flow with idempotency |
| `HealthChecksTests.cs` | /health/live, /health/ready with degraded states |

### 2.3 Worker Tests
**Location:** `tests/LozefMessageCatalogService.IntegrationTests/Workers/`

| Test File | Coverage |
|-----------|----------|
| `EventHandoffRelayTests.cs` | PG → Mongo handoff, max attempts, hash conflict |
| `MongoOutboxDispatcherTests.cs` | At-least-once delivery, receipt deduplication |
| `ProcessingSchedulerTests.cs` | Lease recovery, retry with backoff/jitter, deadline |
| `RetentionWorkerTests.cs` | Handoff purge (24h), Mongo purge (90d) |

### 2.4 Test Infrastructure
**Location:** `tests/LozefMessageCatalogService.IntegrationTests/Common/`

- `TestcontainersFixture.cs` - Shared PostgreSQL, MongoDB, RabbitMQ containers
- `WebApiFactory.cs` - `WebApplicationFactory` with test configuration
- `TestDataSeeder.cs` - Seed departments, categories, test users
- `AuthenticationHelper.cs` - Generate test JWT tokens

---

## 3. ContractTests (`LozefMessageCatalogService.ContractTests`)

### 3.1 OpenAPI Contract Tests
**Location:** `tests/LozefMessageCatalogService.ContractTests/OpenApi/`

| Test File | Coverage |
|-----------|----------|
| `OpenApiSpecTests.cs` | Spec validates, all endpoints documented, schemas match DTOs |
| `ApiVersioningTests.cs` | v1 endpoints present, version in URL, deprecated handling |

### 3.2 Request/Response Contract Tests
**Location:** `tests/LozefMessageCatalogService.ContractTests/Contracts/`

| Test File | Coverage |
|-----------|----------|
| `ReceiveContactContractTests.cs` | Request validation, response shape, status codes |
| `ContactDetailsContractTests.cs` | ETag header, field presence, enum serialization |
| `CatalogPaginationContractTests.cs` | Cursor format, page size limits, empty pages |
| `HistoryContractTests.cs` | Sequence cursor, HistoryPending flag, sanitized details |
| `ReviewContractTests.cs` | If-Match required, OperationId idempotency, 412/428/409 |
| `ReprocessContractTests.cs` | If-Match required, OperationId idempotency, 202/200 |
| `WorkItemsContractTests.cs` | Department scoping, classification snapshot, read flag |

### 3.3 Error Contract Tests
**Location:** `tests/LozefMessageCatalogService.ContractTests/Errors/`

| Test File | Coverage |
|-----------|----------|
| `ProblemDetailsContractTests.cs` | RFC 7807 format, error codes, status codes |

---

## 4. Test Execution Strategy

### Local Development
```bash
# Unit tests only (fast)
dotnet test tests/LozefMessageCatalogService.UnitTests

# Integration tests (requires Docker)
dotnet test tests/LozefMessageCatalogService.IntegrationTests

# Contract tests
dotnet test tests/LozefMessageCatalogService.ContractTests

# All tests with coverage
dotnet test --collect:"XPlat Code Coverage"
```

### CI Pipeline
```yaml
# Unit tests on every commit
- dotnet test tests/LozefMessageCatalogService.UnitTests --no-build

# Integration tests on PR/main (with Testcontainers)
- dotnet test tests/LozefMessageCatalogService.IntegrationTests --no-build

# Contract tests on PR/main
- dotnet test tests/LozefMessageCatalogService.ContractTests --no-build
```

---

## 5. Test Data Principles

1. **Builders over fixtures** - Use `TestDataBuilder` for flexible test data
2. **Isolated databases** - Each test class gets fresh DB (Testcontainers per class)
3. **Deterministic time** - Use `TestClock` for time-dependent logic
4. **Real infrastructure** - Integration tests use real PostgreSQL, MongoDB, RabbitMQ
5. **Contract-first** - Contract tests validate against actual OpenAPI spec

---

## 6. Coverage Targets

| Layer | Target |
|-------|--------|
| Domain | 90%+ |
| Application (Use Cases) | 85%+ |
| Infrastructure (Repositories) | 80%+ |
| API Controllers | 75%+ |
| Workers | 70%+ |