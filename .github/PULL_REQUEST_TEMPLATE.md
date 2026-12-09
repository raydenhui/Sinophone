## Summary

<!-- What changed and why. Link related issues (e.g. Closes #123 or Refs #123). -->

## Verification

- [ ] `pwsh -File scripts/Test.ps1` passes
- [ ] In-game check done (or not needed for this change; see `docs/native-mode-checklist.md` for native text/font changes)

## Checklist (check what applies)

- [ ] Added or updated unit/integration tests for testable logic
- [ ] Updated all four `InterfaceStrings` tables (if settings UI text changed)
- [ ] Updated both `SheetCatalog.Create` and `RawExdTranslationLoader.SheetSpecs` (if sheet list changed)
- [ ] Updated `docs/architecture.md`, `docs/translation-workflow.md`, and/or the three `README*.md` files (if behavior or user setup changed)
