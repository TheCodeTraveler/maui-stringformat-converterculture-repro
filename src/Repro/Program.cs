using System.Globalization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;

// Usage: dotnet run -c Release --project src/Repro -- bug|control|workaround
var leg = args.Length > 0 ? args[0] : string.Empty;

var scenarios = leg switch
{
	// Trigger: ConverterCulture differs from CurrentCulture. Asserts the bug: StringFormat uses CurrentCulture.
	"bug" => new[] { new Scenario("en-US", "de-DE", Mode.StringFormat), new Scenario("tr-TR", "en-US", Mode.StringFormat) },
	// Same bindings, but ConverterCulture equals CurrentCulture, so nothing to ignore. Asserts the explicit culture.
	"control" => new[] { new Scenario("de-DE", "de-DE", Mode.StringFormat), new Scenario("en-US", "en-US", Mode.StringFormat) },
	// Same trigger as bug, but the converter formats with the culture it receives instead of StringFormat.
	"workaround" => new[] { new Scenario("en-US", "de-DE", Mode.ConverterFormats), new Scenario("tr-TR", "en-US", Mode.ConverterFormats) },
	_ => null
};

if (scenarios is null)
{
	Console.Error.WriteLine("Usage: Repro bug|control|workaround");
	return 2;
}

var mauiVersion = typeof(Binding).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
	.Cast<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion.Split('+')[0] ?? "unknown";

var allMatchExpectation = true;
var summaryRows = new List<string>();
foreach (var scenario in scenarios)
{
	CultureInfo.CurrentCulture = new CultureInfo(scenario.Current);
	CultureInfo.CurrentUICulture = new CultureInfo(scenario.Current);
	var converterCulture = new CultureInfo(scenario.ConverterCulture);
	var viewModel = new ViewModel { Value = 1234.5, Other = 2.25 };

	var expectedSingle = string.Format(converterCulture, "{0:N1}", 1234.5);
	var expectedMulti = string.Format(converterCulture, "{0:N1} / {1:N2}", 1234.5, 2.25);
	var currentSingle = string.Format(CultureInfo.CurrentCulture, "{0:N1}", 1234.5);
	var currentMulti = string.Format(CultureInfo.CurrentCulture, "{0:N1} / {1:N2}", 1234.5, 2.25);
	var cultureMismatch = scenario.Current != scenario.ConverterCulture;
	var isStringFormatMode = scenario.Mode == Mode.StringFormat;

	var observed = isStringFormatMode
		? ObserveStringFormatBindings(viewModel, converterCulture)
		: ObserveConverterFormattedBindings(viewModel, converterCulture);

	var kinds = new List<(string Name, string Observed, string Expected, string CurrentCultureText)>
	{
		(isStringFormatMode ? "Binding + StringFormat" : "Binding + converter", observed.Binding, expectedSingle, currentSingle),
		(isStringFormatMode ? "TypedBinding + StringFormat" : "TypedBinding + converter", observed.Typed, expectedSingle, currentSingle),
		(isStringFormatMode ? "MultiBinding + StringFormat" : "MultiBinding + converter", observed.Multi, expectedMulti, currentMulti)
	};
	if (isStringFormatMode)
	{
		kinds.Insert(2, ("Binding + converter + StringFormat", observed.ConverterPlusFormat, expectedSingle, currentSingle));
	}

	var kindsMatch = kinds.All(kind => leg == "bug"
		? kind.Observed == kind.CurrentCultureText && kind.Observed != kind.Expected
		: kind.Observed == kind.Expected);
	var scenarioOk = cultureMismatch == (leg != "control") && kindsMatch && observed.ConverterReceived == converterCulture.Name;
	allMatchExpectation &= scenarioOk;

	Console.WriteLine($"--- CurrentCulture={scenario.Current} ConverterCulture={scenario.ConverterCulture} (converter received {observed.ConverterReceived})");
	foreach (var kind in kinds)
	{
		Console.WriteLine($"{kind.Name}: observed '{kind.Observed}', expected (ConverterCulture) '{kind.Expected}', CurrentCulture would give '{kind.CurrentCultureText}'");
		summaryRows.Add($"| {scenario.Current} | {scenario.ConverterCulture} | {kind.Name} | `{kind.Expected}` | `{kind.CurrentCultureText}` | `{kind.Observed}` |");
	}
	Console.WriteLine($"scenario ok={scenarioOk}");
}

Console.WriteLine($"C24 REPRO RESULT leg={leg} ok={allMatchExpectation} scenarios={scenarios.Length}");
WriteSummary(leg, mauiVersion, allMatchExpectation, summaryRows);
return allMatchExpectation ? 0 : 1;

static void WriteSummary(string leg, string mauiVersion, bool ok, List<string> rows)
{
	var verdict = (leg, ok) switch
	{
		("bug", true) => $"PASS: bug reproduced on Microsoft.Maui.Controls.Core {mauiVersion}: StringFormat output matches CurrentCulture and differs from ConverterCulture.",
		("control", true) => $"PASS: clean on Microsoft.Maui.Controls.Core {mauiVersion}: with ConverterCulture equal to CurrentCulture the output matches ConverterCulture.",
		("workaround", true) => $"PASS: workaround clean on Microsoft.Maui.Controls.Core {mauiVersion}: a converter that formats with its culture argument matches ConverterCulture.",
		("bug", false) => $"FAIL: bug NOT reproduced on Microsoft.Maui.Controls.Core {mauiVersion}: StringFormat may now honor ConverterCulture.",
		_ => $"FAIL: {leg} leg is not clean on Microsoft.Maui.Controls.Core {mauiVersion}."
	};
	var lines = new List<string>
	{
		$"### {leg} leg",
		string.Empty,
		$"**{verdict}**",
		string.Empty,
		"| CurrentCulture | ConverterCulture | Binding kind | Expected (ConverterCulture) | CurrentCulture output | Observed |",
		"|---|---|---|---|---|---|"
	};
	lines.AddRange(rows);
	Directory.CreateDirectory("results");
	File.WriteAllLines(Path.Combine("results", $"{leg}.md"), lines);
}

static Observed ObserveStringFormatBindings(ViewModel viewModel, CultureInfo converterCulture)
{
	var plain = new Label { BindingContext = viewModel };
	plain.SetBinding(Label.TextProperty, new Binding(nameof(ViewModel.Value), stringFormat: "{0:N1}") { ConverterCulture = converterCulture });

	var capture = new CultureCapturingConverter();
	var converterPlusFormat = new Label { BindingContext = viewModel };
	converterPlusFormat.SetBinding(Label.TextProperty, new Binding(nameof(ViewModel.Value), converter: capture, stringFormat: "{0:N1}") { ConverterCulture = converterCulture });

	var multi = new Label { BindingContext = viewModel };
	multi.SetBinding(Label.TextProperty, new MultiBinding
	{
		StringFormat = "{0:N1} / {1:N2}",
		ConverterCulture = converterCulture,
		Bindings = { new Binding(nameof(ViewModel.Value)), new Binding(nameof(ViewModel.Other)) }
	});

	// BindingBase.Create needs the XAML source generator interceptor, so build the typed binding directly.
	var typedBinding = new TypedBinding<ViewModel, double>(static v => (v.Value, true), null, null) { StringFormat = "{0:N1}", ConverterCulture = converterCulture };
	var typed = new Label { BindingContext = viewModel };
	typed.SetBinding(Label.TextProperty, typedBinding);

	return new Observed(plain.Text, converterPlusFormat.Text, multi.Text, typed.Text, capture.Received?.Name);
}

static Observed ObserveConverterFormattedBindings(ViewModel viewModel, CultureInfo converterCulture)
{
	var plainConverter = new CultureFormattingConverter("{0:N1}");
	var plain = new Label { BindingContext = viewModel };
	plain.SetBinding(Label.TextProperty, new Binding(nameof(ViewModel.Value), converter: plainConverter) { ConverterCulture = converterCulture });

	var multi = new Label { BindingContext = viewModel };
	multi.SetBinding(Label.TextProperty, new MultiBinding
	{
		Converter = new CultureFormattingMultiConverter("{0:N1} / {1:N2}"),
		ConverterCulture = converterCulture,
		Bindings = { new Binding(nameof(ViewModel.Value)), new Binding(nameof(ViewModel.Other)) }
	});

	var typedBinding = new TypedBinding<ViewModel, double>(static v => (v.Value, true), null, null) { Converter = new CultureFormattingConverter("{0:N1}"), ConverterCulture = converterCulture };
	var typed = new Label { BindingContext = viewModel };
	typed.SetBinding(Label.TextProperty, typedBinding);

	return new Observed(plain.Text, null, multi.Text, typed.Text, plainConverter.Received?.Name);
}

enum Mode { StringFormat, ConverterFormats }

record Scenario(string Current, string ConverterCulture, Mode Mode);

record Observed(string Binding, string ConverterPlusFormat, string Multi, string Typed, string ConverterReceived);

class ViewModel
{
	public double Value { get; set; }
	public double Other { get; set; }
}

class CultureCapturingConverter : IValueConverter
{
	public CultureInfo Received { get; private set; }
	public object Convert(object value, Type targetType, object parameter, CultureInfo culture) { Received = culture; return value; }
	public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value;
}

class CultureFormattingConverter(string format) : IValueConverter
{
	public CultureInfo Received { get; private set; }
	public object Convert(object value, Type targetType, object parameter, CultureInfo culture) { Received = culture; return string.Format(culture, format, value); }
	public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

class CultureFormattingMultiConverter(string format) : IMultiValueConverter
{
	public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) => string.Format(culture, format, values);
	public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
