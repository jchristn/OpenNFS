# OpenNFS Test Naming

OpenNFS uses Touchstone suite descriptors in `Test.Shared`.

- `Test.Automated` runs the full shared catalog.
- `Test.Xunit3` and `Test.Nunit` expose the same full catalog to IDE test explorers, once as one run-all test and once as one row per case.
- `Test.Aot` runs the full catalog as a native AOT binary (see the `AOT support` section of `README.md`).

## Naming rules

- Suite identifiers should match the long-term suite families documented in `README.md` whenever possible.
- Case identifiers should be short, stable, and descriptive.
- Display names should explain observable behavior rather than implementation details.
- Category tags should come from `Infrastructure/TestCategories.cs`.

## Current baseline suites

- `RpcXdrSuites`
- `FailureSuites`
- `SecuritySuites`
- `NfsV41Suites`
- `NfsV42Suites`
