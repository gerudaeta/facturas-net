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
- `WsfeClient` (WSFEv1 over SOAP 1.2): `GetServerStatusAsync` (`FEDummy`, no auth), `GetNextVoucherNumberAsync` (`FECompUltimoAutorizado` + 1), `LookupVoucherAsync` (`FECompConsultar`, `null` on error 602), `GetSalesPointsAsync`, `GetVoucherTypesAsync`, `GetDocumentTypesAsync`, `GetConceptTypesAsync`, `GetCurrencyTypesAsync`, `GetVatRatesAsync`, `GetTaxTypesAsync`, `GetOptionalTypesAsync`, `GetActivitiesAsync`, `GetReceiverVatConditionsAsync`, `GetQuotationAsync` and `AuthorizeAsync` (`FECAESolicitar`, never retried; returns the parsed response without classifying it). Reads retry once with a fresh ticket on an authentication rejection; there are no transport retries.
- WSFE types: `WsfeVoucher` (request; money in cents `long`, written with exactly two decimals only in the XML, elements in the official WSDL order), `WsfeAuthorizationResponse`, `WsfeVoucherInfo`, `WsfeResult` and the catalog records. Money in responses is also cents (`long`), parsed exactly from the decimal string.
- `ArcaFiscalIssue(Code, Message)`, `ArcaServiceException` (`ARCA_SERVICE_ERROR`) and `ArcaAuthenticationException` (`ARCA_AUTHENTICATION_ERROR`, `ArcaAuthenticationReason`), classified from WSFE codes 600/601 or from normalized provider text.
- `ArcaTransportException.RequestMayHaveBeenSent`: `false` only when the request certainly never left (DNS failure, connection refused, or TLS handshake failure). Caller cancellation always throws `OperationCanceledException`.
- `ArcaValidationException` (`Code`, `Field`, `Expected`, `Window`) and `ArcaValidationCodes` (`ARCA_INPUT_*`): thrown for invalid caller input, before any request that writes to ARCA.
- Domain constants as enums whose values are the ARCA ids: `VoucherType`, `VoucherClass`, `InvoiceFamily`, `DocumentType`, `ReceiverVatCondition`, `IssuerCondition`, `Concept`, `VatRate`; plus `Currency` (`Ars` = `PES`, `Usd` = `DOL`, `FromId`) and `FinalConsumerIdentification.ThresholdCents` (RG 5866, ARS 10,000,000, always applied).
- Issuance input types (money in cents `long`): `IssueRequest`, `Receiver`, `ReceiverDocument`, `ServicePeriod`, `LineItem` (`NetWithVat`, `GrossWithVat`, `Plain`), `LineItemKind`, `VoucherAmounts`, `VoucherVatRate`, `Tribute` and `IssueAmounts`.
- `ArcaClient(httpClient, options, timeProvider?, loggerFactory?, tokenCache?)` with `Wsfe` (`WsfeClient`), `Preview(IssueRequest)` and `GetDateWindow(concept)`. `Preview` is synchronous, performs no I/O, and returns an `IssuePreview` (`VoucherClass`, `VoucherType`, `Date`, `Header`, `Amounts`, `Request`); the request's `VoucherNumber` is 0 because the number is assigned at issuance.
- `FiscalHeader` (concept, document type and number, receiver VAT condition, currency, exchange rate, service dates, payment due date).
- `Receiver.FinalConsumer()`, `Receiver.FinalConsumerWithCuit(cuit)`, `Receiver.FinalConsumerWithDni(dni)` and `Receiver.Registered(RegisteredCondition, cuit)` (the CUIT is required), plus the `RegisteredCondition` enum. A plain `new Receiver { ... }` keeps the numeric-condition rule: any ARCA receiver condition id, always with an explicit document.
- `VoucherDateWindow` (`From`, `To`, `For(concept, today)`): the dates ARCA accepts for a WSFE voucher (products 5 days either side without leaving the month, services 10). Outside it, `Preview` throws `ARCA_INPUT_DATE_OUTSIDE_WINDOW` with `ArcaValidationException.Window`.
- `ArcaInvariantException` (`ARCA_ISSUE_INVARIANT`): the SDK produced a voucher that fails its own WSFE validation.
- The ordinary and retention-legend invoice families are supported; `InvoiceFamily.Fce` is rejected with `ARCA_INPUT_INVALID_VALUE` on `family` until FCE support lands.
- Solution scaffolding, CI and release workflows.

### Changed

- The internal SOAP transport now speaks SOAP 1.1 (WSAA) and SOAP 1.2 (WSFE, `application/soap+xml` with `action` and no `SOAPAction` header) and reads 1.2 faults (`Code/Value`, `Reason/Text`).
