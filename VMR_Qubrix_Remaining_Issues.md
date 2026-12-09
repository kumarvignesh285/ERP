# VMR Qubrix ERP – Remaining Issues, Operational Observations & Hardening Roadmap

**Document ID:** VMR-QBX-QA-REM-001  
**Target Release:** v2.1.0-remediated (RISE Phase 10)  
**Author:** Independent Senior QA Engineer  
**Date:** November 2026  
**Status:** Audit Finalized  

---

## 1. Scope & Objective

As an independent Senior QA Engineer conducting the final Phase 10 regression audit of the **VMR Qubrix ERP** platform, this document provides an exhaustive, transparent disclosure of:
1. Discovered edge cases, cosmetic nuances, or low-priority operational observations identified during regression testing (which were NOT part of the original 25 primary defects).
2. Blocked or partially verified test cases requiring external hardware, third-party network APIs, or live staging infrastructure.
3. Long-term architectural, scalability, and security hardening recommendations for enterprise production deployment.

> [!IMPORTANT]
> In accordance with strict Senior QA governance, none of the newly identified minor operational observations below were modified or hotfixed during this final audit phase. They are cataloged here for prioritization in the subsequent sprint (Phase 11+). All 25 primary defects and security vulnerabilities identified in the baseline QA report have been 100% remediated and verified.

---

## 2. Blocked & Environment-Dependent Tests

The following test scenarios could not be executed to 100% completion in the local development/test environment due to dependencies on physical hardware or live third-party cloud services:

| Item ID | Module / Feature | Dependency / Blocker | Reason for Incomplete Verification | Recommended Staging Action |
| :--- | :--- | :--- | :--- | :--- |
| **BLK-001** | Inventory / POS | Physical USB/Bluetooth Barcode Scanner Hardware | POS barcode scanning input field was verified via software keyboard input and JavaScript event simulation (`keydown` / `input`), but physical scanner hardware timing (inter-character latency < 20ms) requires physical hardware. | Test on physical POS terminal running Zebra/Honeywell barcode scanner in Staging UAT. |
| **BLK-002** | Notifications / CRM | Live SMTP Mail Server Relay | Email notification service uses mock / local logging provider in test environment; live TLS handshake to SMTP servers (e.g. SendGrid, Office 365) was not tested against live network credentials. | Configure active staging SMTP credentials and verify transactional email delivery. |
| **BLK-003** | CRM / SMS Integration | Third-Party SMS Gateway API (Twilio / Fast2SMS) | SMS delivery relies on external REST webhooks. API keys are sanitized in development; endpoint mocks verified payload structure, but live telecom delivery was unverified. | Provision sandbox API credentials and conduct end-to-end SMS dispatch tests. |
| **BLK-004** | Sales / Payment Gateway | Live Razorpay / Stripe Webhook Verification | In-app payment recording functions properly via manual vouchers; online payment gateway webhook signatures were verified via unit tests, but live gateway sandbox test cards require active internet webhook tunneling. | Run live test card transactions via ngrok tunnel in Staging environment. |
| **BLK-005** | Production Remote DB | Remote Database Server `5.9.179.194` | Local baseline was tested on verified SQL Server Express 2025 instance; remote host was strictly isolated per architectural safety rules to prevent accidental production disruption. | Execute final migration script against sanitized staging clone of remote database. |

---

## 3. Discovered Minor Observations & Edge Cases (Low / Informational)

The following observations were noted during manual view audits and exploratory regression runs. None of these affect transaction integrity or security isolation.

```
+-----------------------------------------------------------------------------------+
| ID           | Module        | Severity | Description                             |
+-----------------------------------------------------------------------------------+
| OBS-MIN-001  | Reports (PDF) | Low      | QuestPDF Fallback Font on Minimal OS    |
| OBS-MIN-002  | Master Data   | Low      | Customer GSTIN Regex Format Strictness  |
| OBS-MIN-003  | Dashboard     | Info     | In-Memory Cache Invalidation on Bulk    |
| OBS-MIN-004  | UI / Mobile   | Info     | DataTables Horizontal Scroll on 320px   |
| OBS-MIN-005  | Security      | Info     | Missing Strict CSP Headers in Program   |
+-----------------------------------------------------------------------------------+
```

### Detailed Observation Log:

#### OBS-MIN-001: QuestPDF Fallback Font on Minimal OS Containers
- **Module:** Reports & Analytics (PDF Export)
- **Severity:** Low / Informational
- **Description:** QuestPDF was hardened with `QuestPDF.Settings.ThrowOnMissingFontFamilies = false;` and `QuestPDF.Settings.UseSystemFonts = true;`. While this prevents crashes on environments lacking Arial, in minimal Alpine Linux docker containers without standard TrueType fonts, the resulting PDF may default to the system generic serif font, causing slight kerning variations in printed tabular lines.
- **Recommendation:** Package `msttcorefonts` or embed an open-source TTF font (such as Google Inter or Roboto) directly into the QuestPDF font manager during application startup.

#### OBS-MIN-002: Customer GSTIN Regex Format Strictness
- **Module:** Customer Master
- **Severity:** Low
- **Description:** Customer GSTIN validation ensures 15 alphanumeric characters. However, it does not strictly validate the 14th character ("Z" default) and the 15th checksum character against the Indian GST Luhn-mod-36 checksum algorithm.
- **Recommendation:** Implement a dedicated `IndianGstChecksumValidator` helper to reject mistyped customer GSTINs before saving.

#### OBS-MIN-003: In-Memory Cache Invalidation on Large Bulk Operations
- **Module:** Dashboard & Reporting
- **Severity:** Informational
- **Description:** Dashboard KPI calculations utilize in-memory caching with a 5-minute sliding expiration. When massive bulk imports or database adjustments occur via background jobs, the dashboard may display cached metrics until the cache expires or is manually cleared.
- **Recommendation:** Introduce a cache invalidation signal (`IMemoryCache.Remove($"Dashboard_{companyId}")`) in `InventoryService.ApplyAdjustmentAsync` and `SalesService.CreateInvoiceAsync`.

#### OBS-MIN-004: DataTables Horizontal Scroll on Ultra-Narrow Viewports (< 360px)
- **Module:** UI & DataTables
- **Severity:** Cosmetic / Low
- **Description:** On extremely small mobile viewports (e.g. 320px screen width), wide financial tables with 9+ columns require horizontal scrolling despite responsive container wrapping. The sticky action column remains accessible, but users must scroll to view line-item tax breakdowns.
- **Recommendation:** Enable DataTables Child Row Accordion view (`responsive: { details: { type: 'inline' } }`) for viewports under 480px.

#### OBS-MIN-005: Missing Content Security Policy (CSP) Headers
- **Module:** Settings & Security
- **Severity:** Hardening / Informational
- **Description:** While global Antiforgery, X-Frame-Options (`SAMEORIGIN`), and X-Content-Type-Options (`nosniff`) are configured, modern Content-Security-Policy (CSP) headers are not explicitly injected by middleware in `Program.cs`.
- **Recommendation:** Add CSP middleware defining `default-src 'self'; script-src 'self' 'unsafe-inline' https://cdn.jsdelivr.net;` in production pipeline.

---

## 4. Enterprise Architecture & Scalability Roadmap

For multi-tenant SaaS scaling beyond 50 concurrent companies and 500+ active users, the following architectural enhancements are strongly recommended for future release phases:

```mermaid
flowchart TD
    subgraph Client Layer
        Web["Web Browsers / Mobile"]
        POS["POS Terminals / Scanners"]
    end

    subgraph Ingress & Gateway
        LB["Load Balancer / Cloudflare"]
        CSP["WAF & CSP Rate Limiter"]
    end

    subgraph Application Tier
        App1["VMR Qubrix Node 1"]
        App2["VMR Qubrix Node 2"]
        Redis[("Redis Distributed Cache & Session Store")]
    end

    subgraph Data Tier
        DB_Write[("SQL Server Primary (Writes)")]
        DB_Read[("SQL Server Read Replica (Reports)")]
    end

    Web --> LB
    POS --> LB
    LB --> CSP
    CSP --> App1
    CSP --> App2
    App1 <--> Redis
    App2 <--> Redis
    App1 --> DB_Write
    App2 --> DB_Write
    App1 -.-> DB_Read
    App2 -.-> DB_Read
```

### 1. Distributed Caching & Session State (Redis)
- **Current State:** Single-instance ASP.NET Core `IMemoryCache` and in-process session cookies.
- **Roadmap Item:** Integrate `Microsoft.Extensions.Caching.StackExchangeRedis` so that tenant cache invalidations and user session tokens are shared across multi-node load-balanced container clusters.

### 2. Database Read Replicas for Financial Reports
- **Current State:** All queries execute against the primary OLTP SQL Server database.
- **Roadmap Item:** Configure EF Core `DbConnectionInterceptor` or separate `ReportingDbContext` to route heavy report queries (e.g. Stock Ledger, Trial Balance, General Ledger) to read-only SQL Server replicas, offloading OLTP transaction overhead.

### 3. OpenTelemetry Distributed Tracing & APM
- **Current State:** Serilog file logging and database `AuditLog` table.
- **Roadmap Item:** Add OpenTelemetry tracing instrumentation (`AddAspNetCoreInstrumentation`, `AddEntityFrameworkCoreInstrumentation`) exporting spans to Prometheus/Grafana or Azure Application Insights for real-time latency anomaly detection.

### 4. Background Job Offloading (Hangfire)
- **Current State:** Large operations (like bulk report PDF/Excel generation) run synchronously in HTTP request threads.
- **Roadmap Item:** Integrate Hangfire or Temporal.io to process report generation and asynchronous document archiving in isolated background worker pools.

---

## 5. QA Engineer Sign-Off

The issues listed above represent minor operational enhancements and environment-dependent tests that do not undermine the core stability, transactional integrity, or tenant isolation of VMR Qubrix ERP. All 25 critical, high, and medium defects from the original QA audit report are confirmed resolved.

**Sign-off Status:** APPROVED WITH OPERATIONAL RECOMMENDATIONS  
**Senior QA Engineer:** Independent Quality Assurance Lead  
**Link:** [VMR_Qubrix_Remaining_Issues.md](file:///d:/Vicky/Projects/ERP/VMR_Qubrix_Remaining_Issues.md)
