# Changelog

All notable changes to this project are documented in this file.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added

- `ArcaEnvironment` (`Test`, `Production`) and `ArcaService` (`Wsaa`, `Wsfe`, `Wsmtxca`, `PadronA5`, `PadronA13`).
- `ArcaEndpoints.GetUrl(service, environment)` returning the ARCA SOAP endpoint URLs.
- `ArcaOptions` with `Validate()` and `FromEnvironment()` (reads `ARCA_TAX_ID`, `ARCA_ENVIRONMENT`, `ARCA_CERTIFICATE_PEM`, `ARCA_PRIVATE_KEY_PEM`). The environment is always required.
- `ArcaEnvironmentVariables` with the names of the `ARCA_*` variables.
- `ArcaException` (base, with `Code`) and `ArcaConfigurationException` (`ARCA_CONFIGURATION_ERROR`).
- `WsaaClient.GetTicketAsync(service, forceRefresh, cancellationToken)`: obtains WSAA access tickets (TRA signed with `SignedCms`, SOAP 1.1 `loginCms`), caches them with a 60 s refresh margin and shares in-flight logins per environment/service/certificate. Recovers from `coe.alreadyAuthenticated` through the cache.
- `WsaaTicket` (`Token`, `Sign`, `ExpiresAt`; `ToString()` never prints the secrets), `ITokenCache` and the thread-safe `InMemoryTokenCache`.
- `ArcaTransportException` (`ARCA_TRANSPORT_ERROR`), `ArcaSoapFaultException` (`ARCA_SOAP_FAULT`) and `ArcaInvalidSoapResponseException` (`ARCA_INVALID_SOAP_RESPONSE`); `Token`/`Sign` are redacted from messages and response previews.
- `ArcaOptions.Timeout` (default 30 s, must be greater than zero).
- Solution scaffolding, CI and release workflows.
