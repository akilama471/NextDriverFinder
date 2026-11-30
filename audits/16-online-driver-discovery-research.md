# 16 – Online Driver Discovery Research

## Purpose
Document permitted online driver discovery mechanisms when an offline driver is not found in `D:\DriverPack`.

## Technical Findings
- **DriverPack Endpoints (`config.js`)**: `config.js` lists `update.drp.su`, `dl.drp.su`, `download.driverpacks.net` over HTTP. No documented public REST SDK/API specification is shipped in the offline distribution, and `drp.su` endpoints are proprietary to DriverPack's online client.
- **Microsoft Update Catalog**: `https://www.catalog.update.microsoft.com/Search.aspx?q=<HWID>` provides a public web search for WHQL-signed `.cab` driver packages by Hardware ID, Vendor/Device ID, or driver name.
- **Manufacturer Support Portals**: Intel, AMD, NVIDIA, Realtek, Lenovo, Dell, HP provide official web portals for manual/assisted lookup.

## Implementation Recommendations
- Implement an extensible `IOnlineDriverProvider` abstraction:
  1. `MicrosoftUpdateCatalogProvider`: Queries public Microsoft Update Catalog search by Hardware ID / Compatible ID over HTTPS (respecting standard HTTP requests without bypassing anti-bot controls), parsing available driver packages and offering direct `.cab` download links or browser-assisted fallback if gated.
  2. `ManufacturerPortalProvider`: Generates verified official manufacturer lookup URLs (Intel, AMD, NVIDIA, Dell, HP, Lenovo) for browser-based manual discovery.
  3. Never scrape private/undocumented endpoints or bypass CAPTCHA/anti-bot checks.
