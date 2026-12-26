# STAR MULTIMEDIA v2.0 — Security & Privacy Design

---

## 1. Current Baseline Security Posture (Phase 0 Audit)

| Control | Current State | Gap / Action |
|---|---|---|
| Secrets in repo | Clean (0 regex matches in `*.json`/`*.cs`) | Maintain via `dotnet user-secrets` + CI secret scanning (`gitleaks`) |
| Authentication / RBAC | **None** | Add ASP.NET Core Identity / cookie + JWT auth (Phase 13, start schema in Phase 3) |
| Rate limiting | IP-based fixed window (`429`) | Add per-user/endpoint policies & Redis coordination for multi-instance |
| Payload limits | `8–10 MB` API, `16–20 MB` multipart | Enforce per-endpoint limits + magic-byte file verification |
| Upload path traversal | Checked in `ImgToTextController.TryBuildSafeUploadPath` | Replace filename-based downloads with opaque `ArtifactId` lookup in SQL Server |
| CORS | Dev allows `localhost:5078/5080` + fallback `AllowAnyOrigin` | Enforce explicit origin allowlist; never combine `AllowAnyOrigin` + `AllowCredentials` |
| `DetectionController_test` | Exposed in Production (500 DI error) | Remove or gate with `#if DEBUG` / env check (Phase 1) |
| TLS / HTTPS | `UseHttpsRedirection()` active on HTTP-only local dev | Enable only when HTTPS endpoint is configured; enforce HSTS + TLS 1.2+ in deployed envs |
| Audit logging | Only basic HTTP timing JSONL | Structured `AuditEvent` table + Serilog redaction |
| Privacy (camera/face) | Local webcam processed in memory; 3 legacy PNGs committed | No raw frame storage by default; explicit recording toggle; no face *identification* |

---

## 2. Authentication & Authorization (RBAC)

- **Identity:** ASP.NET Core Identity (or OIDC integration if deployed inside an enterprise SSO) storing salted Argon2id/PBKDF2 password hashes in `ApplicationUser`.
- **Browser UI (`STAR.Web`):** `HttpOnly`, `Secure` (prod), `SameSite=Lax` auth cookies + CSRF anti-forgery tokens on state-changing MVC/form calls.
- **API & SignalR (`STAR.Api`):** Cookie auth (same-site) or short-lived JWT access tokens (`15 min`) + rotating refresh tokens. SignalR validates token via `OnMessageReceived` and enforces session ownership inside `JoinSession` / `LeaveSession` / `ProcessFrame`.
- **Internal `python-ai` service:** Bound to `127.0.0.1` / private container network, requires `X-Internal-Token` header checked with constant-time comparison (`CryptographicOperations.FixedTimeEquals`).

### Roles Matrix

| Role | Vision / Gestures | Document AI | Safety Alerts | Research Lab | Analytics | Users / Settings / Audit |
|---|---|---|---|---|---|---|
| `Viewer` | View own/assigned | View/download assigned | View | View | View summary | Read non-secret |
| `Operator` | Run live sessions, export | Upload, OCR, export | Ack alerts | Run preset bench | View full | Read non-secret |
| `Researcher` | Run sessions | Upload/compare | View | Register/activate models, export | View full | Read non-secret |
| `Admin` | Full | Full | Full + configure rules | Full | Full | Full + manage users & audit |

---

## 3. File Upload & Media Security

1. **Allowlist extensions AND magic bytes** (verify PNG/JPEG/BMP/PDF/MP4 signatures, reject spoofed extensions & polyglots).
2. **Limits:** Images `<= 10 MB`, PDFs `<= 50 MB`, Video uploads `<= 250 MB` (streaming upload, never buffering whole video in RAM).
3. **Storage isolation:** Save under `StorageRoot` **outside `wwwroot/`** using server-generated GUID filenames (`<jobId>/source.<ext>`). Serve exclusively through authenticated streaming endpoints with `Content-Disposition: attachment` and `X-Content-Type-Options: nosniff`.
4. **PDF/Image decompression bombs:** Cap max pixel dimensions (e.g., `6000×6000`) and PDF page count (e.g., `200` pages) before decoding.
5. **Cleanup:** Temp files deleted in `finally` blocks; expired artifacts purged automatically.

---

## 4. Responsible AI & Privacy Guardrails

- **No default frame storage:** Raw camera frames remain transient in memory unless `CameraSource.RecordingEnabled == true` AND user explicitly clicks Record.
- **No face identification / recognition:** YuNet detects *face bounding boxes and 5 landmarks only* (no identity embeddings, no watchlist matching). Adding face identification requires separate legal/privacy review and explicit user approval.
- **Facial-expression disclaimer:** FER+ outputs must be labeled `expressionEstimate` with `advisory: true` — **never** represented as reliable evidence of a person's internal emotional state, intent, or truthfulness.
- **Safety alerts disclaimer:** Zone intrusion and presence alerts are **advisory** and must not be used as sole safety-critical interlocks without target-environment validation.
- **Log redaction:** Never log base64 frame data, OCR extracted text (sensitive PII), passwords, tokens, or connection strings.

---

## 5. Secrets & Supply Chain

- Local development: `dotnet user-secrets` + `.env` (gitignored) for `python-ai`.
- CI/CD & Production: Environment variables / GitHub Actions Secrets / Azure Key Vault.
- Add automated security checks in CI: `dotnet list package --vulnerable --include-transitive`, `pip-audit`, and `gitleaks` (never hard-block silently; fail on High/Critical with documented suppression workflow).
- Vendor critical CDN JS assets (`signalr.min.js`, optionally MediaPipe files) or apply Subresource Integrity (SRI) hashes.
