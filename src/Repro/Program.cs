using System.Globalization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;

// Usage: dotnet run -c Release --project src/Repro -- bug|control|fix
// Every leg prints "C24 REPRO RESULT leg=<leg> ok=<True|False> ..." and exits 0 only when ok=True.
var leg = args.Length > 0 ? args[0] : string.Empty;

var scenarios = leg switch
{
	// Trigger: ConverterCulture differs from CurrentCulture. Asserts the bug: StringFormat uses CurrentCulture.
	"bug" => new[] { new Scenario("en-US", "de-DE", Mode.StringFormat), new Scenario("tr-TR", "en-US", Mode.StringFormat) },
	// Same bindings, but ConverterCulture equals CurrentCulture, so nothing to ignore. Asserts the explicit culture.
	"control" => new[] { new Scenario("de-DE", "de-DE", Mode.StringFormat), new Scenario("en-US", "en-US", Mode.StringFormat) },
	// Same trigger as bug, but the converter formats with the culture it receives instead of StringFormat.
	"fix" => new[] { new Scenario("en-US", "de-DE", Mode.ConverterFormats), new Scenario("tr-TR", "en-US", Mode.ConverterFormats) },
	_ => null
};

if (scenarios is null)
{
	Console.Error.WriteLine("Usage: Repro bug|control|fix");
	return 2;
}

var allMatchExpectation = true;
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

	var observed = scenario.Mode == Mode.StringFormat
		? ObserveStringFormatBindings(viewModel, converterCulture)
		: ObserveConverterFormattedBindings(viewModel, converterCulture);

	var (singleOk, multiOk) = leg == "bug"
		? (observed.Binding == currentSingle && observed.Typed == currentSingle && observed.ConverterPlusFormat == currentSingle && observed.Multi == currentMulti,
			observed.Binding != expectedSingle && observed.Typed != expectedSingle && observed.ConverterPlusFormat != expectedSingle && observed.Multi != expectedMulti)
		: (observed.Binding == expectedSingle && observed.Typed == expectedSingle && observed.ConverterPlusFormat == expectedSingle && observed.Multi == expectedMulti,
			observed.ConverterReceived == converterCulture.Name);

	var scenarioOk = cultureMismatch == (leg != "control") && singleOk && multiOk && observed.ConverterReceived == converterCulture.Name;
	allMatchExpectation &= scenarioOk;

	Console.WriteLine($"--- CurrentCulture={scenario.Current} ConverterCulture={scenario.ConverterCulture} expected='{expectedSingle}' / '{expectedMulti}'");
	Console.WriteLine($"Binding StringFormat:            '{observed.Binding}'");
	Console.WriteLine($"Converter + StringFormat (fix leg: converter only): '{observed.ConverterPlusFormat}' (converter received {observed.ConverterReceived})");
	Console.WriteLine($"MultiBinding StringFormat:       '{observed.Multi}'");
	Console.WriteLine($"TypedBinding StringFormat:       '{observed.Typed}'");
	Console.WriteLine($"scenario ok={scenarioOk}");
}

Console.WriteLine($"C24 REPRO RESULT leg={leg} ok={allMatchExpectation} scenarios={scenarios.Length}");
return allMatchExpectation ? 0 : 1;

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

	return new Observed(plain.Text, plain.Text, multi.Text, typed.Text, plainConverter.Received?.Name);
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
