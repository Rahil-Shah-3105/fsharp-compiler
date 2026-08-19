
using System.Globalization;
using System.Windows.Controls;
using Microsoft.Extensions.Logging;

namespace Microsoft.VisualStudio.FSharp.UIResources
{

    public class IntegerRangeValidationRule : ValidationRule
    {
		private static readonly Microsoft.Extensions.Logging.ILogger _logger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        public IntegerRangeValidationRule()
            : base(ValidationStep.RawProposedValue, true)
        {
		_logger.LogDebug(">>> Entering IntegerRangeValidationRule()");
		_logger.LogDebug("<<< Exiting IntegerRangeValidationRule()");
        }

        public int Min { get; set; }

        public int Max { get; set; }

        public override ValidationResult Validate(object value, CultureInfo cultureInfo)
        {
			_logger.LogDebug(">>> Entering Validate(value={Value},cultureInfo={CultureInfo})", value, cultureInfo);
            if (value is string)
            {
                var text = (string)value;
				_logger.LogDebug("Validate(value={Value},cultureInfo={CultureInfo}): text → {Text}", value, cultureInfo, text);
                int i = 0;
                if (int.TryParse(text, out i) &&
                    i >= Min && i <= Max)
                {
                    return ValidationResult.ValidResult;
                }
            }

			_logger.LogDebug("<<< Exiting Validate(value={Value},cultureInfo={CultureInfo})", value, cultureInfo);
            return new ValidationResult(false, $"Expected a number between {Min} and {Max}");
        }
    }
}
