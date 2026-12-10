# Localization

## Resource files

Locale resources are UTF-8 JSON files under `src/Vmd2Anim.Neo/Locales`. Use a BCP 47 language tag for the filename, such as `en-US.json` or `zh-CN.json`.

```json
{
  "id": "en-US",
  "name": "English",
  "readme": "README.md",
  "strings": {
    "action.convert": "Convert",
    "output.humanoid.normal": "Humanoid (Normal)",
    "queue.fileCount": "{0} files"
  }
}
```

- `id` must match the filename and use a valid language tag.
- `name` is the language's native display name, shown in the language selector.
- `readme` names the user guide included in the app package.
- `strings` maps stable, case-sensitive String IDs to display text. Use dot-separated groups with camelCase names. Keep IDs unchanged when wording changes.

All locale files are embedded automatically. The language selector reads their IDs and names directly; adding a language requires no selector code changes. Include the corresponding user guide in the build script if adding one.

## Referencing text

Use `{local:Loc 'action.convert'}` in XAML, `L.T("action.convert")` for plain text, and `L.F("queue.fileCount", count)` for composite formatting. Keep the same argument indexes and compatible format specifiers in every translation. Translate the entire sentence rather than concatenating translated fragments.

Do not use the middle dot (U+00B7) as a separator or decoration. Use parentheses for qualifiers, colons for labels, and sentence punctuation or commas for messages. Localization checks reject this character in every locale string.

For changing status text, use `SetStatus`, `SetProgress` and `SetDetail` with the String ID and arguments. These retain the original message until display time, so switching languages also updates existing messages. External diagnostics use literal messages and are never treated as String IDs.

## Language selection and fallback

The default preference is `system`. The app tries the exact Windows display language, then a supported locale with the same language, then `en-US`. A manual choice takes precedence. Legacy `en` preferences migrate to `en-US`.

Missing translations fall back to `en-US`. Unknown String IDs produce an error so missing resources cannot silently appear as interface text.

## Repository language rules

Keep source code, tests, scripts, workflow files and default documentation in English. Translated display text belongs in locale JSON files. Translated documents must include the language tag in their filename, such as `README.zh-CN.md` or `v1.0.1.zh-CN.md`. Unicode path and bone-name test fixtures may use escaped code points to verify non-ASCII input handling.

Run `dotnet run --project tests/Vmd2Anim.Neo.Tests -c Release` to check resource metadata, String IDs, formatting arguments, fallback behavior, source references and live language switching.
