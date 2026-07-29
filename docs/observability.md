# Observability

Legivum provides safe local logging, minimal health probes, and optional
vendor-neutral OpenTelemetry export. A default self-hosted installation does
not contact an external telemetry service.

## Default behavior

- Structured JSON logs are written to standard output with UTC timestamps,
  scopes, and trace/span correlation.
- OpenTelemetry export is disabled.
- No telemetry provider, exporter, background export loop, or telemetry
  network attempt is created while export is disabled.
- Liveness and readiness endpoints remain available independently of
  telemetry export.

Container runtimes may collect standard output without enabling OpenTelemetry.
The operator owns log storage, access, rotation, and retention.

## Health endpoints

Health endpoints are anonymous operational routes. They are deliberately
excluded from the versioned product OpenAPI contract.

| Route | Meaning | Healthy | Unhealthy |
| --- | --- | --- | --- |
| `GET\|HEAD /health/live` | The process can serve requests; no database or exporter check runs | `200` | Not dependency-based |
| `GET\|HEAD /health/ready` | PostgreSQL is reachable and its applied migration set exactly matches this application | `200` | `503` |

Healthy GET responses contain exactly:

```json
{"status":"healthy"}
```

Unhealthy GET responses contain exactly:

```json
{"status":"unhealthy"}
```

Both use `application/json; charset=utf-8`. Their content lengths are `20` and
`22` bytes respectively. HEAD returns the same status and hypothetical GET
content length with an empty body.

Every health response includes:

```text
Cache-Control: no-store, no-cache
Pragma: no-cache
Expires: Thu, 01 Jan 1970 00:00:00 GMT
```

Methods other than GET and HEAD return `405` with `Allow: GET, HEAD`.

Readiness is read-only. It opens a request-scoped database context, compares
known and applied migration identifiers, and has a three-second check timeout.
An unreachable, unmigrated, partially migrated, or application-unknown future
schema returns the same detail-free `503` response. The runtime host never
applies migrations and never calls `EnsureCreated`.

## Enable OTLP export

Export requires both an explicit Legivum switch and the standard base OTLP
endpoint:

```text
Observability__OpenTelemetry__Enabled=true
OTEL_EXPORTER_OTLP_ENDPOINT=https://collector.example:4317
```

The first name is the .NET environment-variable form of
`Observability:OpenTelemetry:Enabled`. Equivalent configuration may be placed
in the normal ASP.NET Core configuration sources.

The endpoint must be an absolute `http` or `https` URI with a host. A base path
is allowed; user information, query strings, and fragments are rejected.
Do not put credentials in the URI. Use the standard
`OTEL_EXPORTER_OTLP_HEADERS` setting when the collector requires
authentication, and protect it as a deployment secret.

The base `OTEL_EXPORTER_OTLP_ENDPOINT` remains required even when standard
per-signal exporter settings are also used. Protocol, headers, timeout, and
trace sampling are controlled by standard OpenTelemetry environment
configuration, including:

- `OTEL_EXPORTER_OTLP_PROTOCOL`
- `OTEL_EXPORTER_OTLP_HEADERS`
- `OTEL_EXPORTER_OTLP_TIMEOUT`
- `OTEL_TRACES_SAMPLER`
- `OTEL_TRACES_SAMPLER_ARG`

When export is enabled without an endpoint, startup fails with:

```text
OpenTelemetry OTLP endpoint is required when telemetry export is enabled.
```

An invalid endpoint fails with:

```text
OpenTelemetry OTLP endpoint must be an absolute HTTP or HTTPS URI without user information, query, or fragment.
```

Neither message reflects the rejected value. Collector or exporter failure
does not change process liveness or database readiness.

## Exported signals

All three signals use the same resource identity:

| Attribute | Value |
| --- | --- |
| `service.namespace` | `Legivum` |
| `service.name` | `Legivum.Host` |
| `service.version` | Host assembly informational version |

Logs use the built-in `ILogger` OpenTelemetry provider. The unexpected-request
boundary emits a stable event, status, error code, and trace correlation
without attaching the exception object.

Traces cover ASP.NET Core server requests. Health requests are filtered as
probe noise. Server span names use the normalized route template and method.
Raw URL/path/query, user-agent, untrusted server/client address, sensitive
headers, exception message/stack, and inbound trace-state values are removed
before export.

Metrics include ASP.NET Core request duration and the built-in
`System.Runtime` meter. Request-duration dimensions are restricted to:

- `error.type`
- `http.request.method`
- `http.response.status_code`
- `http.route`
- `network.protocol.version`
- `url.scheme`

The request-duration stream has a cardinality limit of `256`. Exemplars are
disabled so attributes excluded from metric aggregation cannot reappear as
filtered exemplar tags.

## Privacy boundary

Legivum telemetry is operational, not product analytics. It must not contain
request bodies, raw query values, authorization/cookie data, book or note
content, OCR input, resource identifiers, connection strings, or OTLP
credentials. Database SQL command instrumentation is not enabled.

Application code must continue to log stable event identifiers and bounded
operational fields rather than user-authored content. Processors are
defense-in-depth and do not make arbitrary sensitive log messages safe.

The repository does not install a collector, dashboard, alerting service, or
remote retention policy. A self-hosting operator chooses the destination,
egress policy, access controls, and retention when enabling export.

## Verification

The observability work item can be validated through the provider-neutral
repository command:

```bash
./scripts/legivum verify-work-item M0-OBS-001
```

PowerShell users run:

```powershell
./scripts/legivum.ps1 verify-work-item M0-OBS-001
```

The suite includes exact health contracts, real PostgreSQL readiness and
cancellation behavior, three-signal export/redaction tests, contract drift,
migration drift, and production builds.
