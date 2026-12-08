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
- Solution scaffolding, CI and release workflows.
