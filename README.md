# maui-stringformat-converterculture-repro

`Binding.StringFormat`, `TypedBinding.StringFormat` and `MultiBinding.StringFormat` ignore `ConverterCulture` and format with `CultureInfo.CurrentCulture`, so `{Binding Value, StringFormat='{0:N1}', ConverterCulture=de-DE}` shows `1,234.5` on an en-US device. In WPF, which MAUI copied `ConverterCulture` from, `StringFormat` honors it.

CI: [proving run](https://github.com/TheCodeTraveler/maui-stringformat-converterculture-repro/actions/runs/47264038911)
Upstream issue: dotnet/maui#41246

## Reproduce locally

Managed, no device or workload (needs the .NET 11.0.100 SDK):

```
dotnet run -c Release --project src/Repro -- bug         # exit 0: StringFormat uses CurrentCulture
dotnet run -c Release --project src/Repro -- control     # exit 0: same bindings, ConverterCulture == CurrentCulture
dotnet run -c Release --project src/Repro -- workaround  # exit 0: a culture-aware converter honors ConverterCulture
```

## Observed vs expected

CurrentCulture `en-US`, ConverterCulture `de-DE`, value `1234.5`, format `{0:N1}`:

- Observed: `1,234.5` for `Binding`, `TypedBinding` and `Binding` with a converter (the converter itself receives `de-DE`); `1,234.5 / 2.25` for `MultiBinding`.
- Expected: `1.234,5` and `1.234,5 / 2,25`.
- Mirror: CurrentCulture `tr-TR`, ConverterCulture `en-US` gives `1.234,5` instead of `1,234.5`.
- One binding therefore uses two cultures: the converter gets `ConverterCulture`, `StringFormat` gets `CurrentCulture`. Unset, `ConverterCulture` is `CurrentUICulture`, but `StringFormat` is always `CurrentCulture`.

The feature was requested for exactly this case: xamarin/Xamarin.Forms#12181 has `StringFormat={}{0:N}, ConverterCulture=de-DE` as its only use case, and dotnet/maui#5696 forwarded it.

## Versions

- `Microsoft.Maui.Controls.Core` 11.0.10, SDK 11.0.100 (`global.json`), `net11.0` console, runners `ubuntu-24.04` and `windows-2025`
- The code is identical on `main`.

## Legs

[`.github/workflows/repro.yml`](.github/workflows/repro.yml) is green only when the bug leg shows the bug AND the control and workaround legs are clean. Each leg also writes a verdict and a per-binding expected-vs-observed table (`results/<leg>.md`) to the job summary. Each leg prints `C24 REPRO RESULT leg=<leg> ok=<bool>`; a missing marker fails the leg. 

| Leg | Role | Proves |
|---|---|---|
| `bug` | bug | `Binding`, `TypedBinding`, `Binding`+converter and `MultiBinding` format with `CurrentCulture` and not with `ConverterCulture`, for en-US/de-DE and tr-TR/en-US |
| `control` | control | identical bindings with `ConverterCulture` equal to `CurrentCulture` (de-DE/de-DE, en-US/en-US) give the expected output, so only the culture mismatch triggers the bug |
| `workaround` | workaround | a converter that calls `string.Format(culture, ...)` with its `culture` argument, and no `StringFormat`, honors `ConverterCulture`. This is a per-binding workaround, not a general fix |

## Root cause and recommended fix

- `BindingBase.TryFormat` (`BindingBase.cs`) calls `string.Format(format, arg0)` and `string.Format(format, args)`, which use `CurrentCulture`. `Binding.GetSourceValue`, `TypedBinding` and `MultiBinding` pass `ConverterCulture` only to the converter.
- Fix: give `TryFormat` an `IFormatProvider` and pass the explicitly set culture, `_converterCulture ?? CultureInfo.CurrentCulture` (`TypedBindingBase` already exposes it as `ConverterCultureValue`). The public `ConverterCulture` getter can't be used: it falls back to `CurrentUICulture` and never returns null, so every `StringFormat` binding without a `ConverterCulture` would change culture. With the explicit field, only bindings that set `ConverterCulture` change, and unset ones keep today's `CurrentCulture` behavior. Update the `ConverterCulture` XML docs.
- Optionally pass an explicit `ConverterCulture` to the implicit string conversion too (`BindingExpressionHelper`, `BindableProperty`), as WPF does.
