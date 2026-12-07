<!-- Thanks for contributing to DeskDot. Keep PRs focused on one change. -->

## What does this change?

<!-- One or two sentences describing the behavior change. -->

## Why?

<!-- Context and issue link if applicable. -->

## How was it verified?

- [ ] `dotnet build DeskDot.sln -c Release` succeeds with `0` warnings
- [ ] `dotnet test tests/Core.Tests/DeskDot.Core.Tests.csproj -c Release` passes
- [ ] Checked relevant items in `docs/TESTING.md` on Windows

## Checklist

- [ ] Pure logic stays in `src/Core` with unit tests in `tests/Core.Tests`
- [ ] Zero new external dependencies unless justified in `docs/ARCHITECTURE.md`
- [ ] No fake/mock metrics displayed in production UI
- [ ] Failures degrade gracefully without crashing the WPF dispatcher
