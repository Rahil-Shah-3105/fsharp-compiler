using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using Microsoft.Extensions.Logging;

namespace Microsoft.VisualStudio.FSharp.UIResources
{
	private static readonly Microsoft.Extensions.Logging.ILogger _logger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
    /// <summary>
    /// Interaction logic for LanguageServicePerformanceOptionControl.xaml
    /// </summary>
    internal partial class LanguageServicePerformanceOptionControl : UserControl
    {
        public LanguageServicePerformanceOptionControl()
        {
			_logger.LogDebug(">>> Entering LanguageServicePerformanceOptionControl()");
            InitializeComponent();
			_logger.LogDebug("<<< Exiting LanguageServicePerformanceOptionControl()");
        }
    }
}
