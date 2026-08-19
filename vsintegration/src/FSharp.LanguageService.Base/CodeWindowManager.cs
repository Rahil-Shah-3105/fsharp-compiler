// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using System;
using System.Collections;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;
using Ole = Microsoft.VisualStudio.OLE.Interop;
using IOleServiceProvider = Microsoft.VisualStudio.OLE.Interop.IServiceProvider;
using IServiceProvider = System.IServiceProvider;
using Microsoft.VisualStudio.FSharp.LanguageService.Resources;
using Microsoft.Extensions.Logging;

namespace Microsoft.VisualStudio.FSharp.LanguageService {
    /// <summary>
    /// CodeWindowManager provides a default implementation of the VSIP interface IVsCodeWindowManager
    /// and manages the LanguageService, Source, ViewFilter, and DocumentProperties objects associated
    /// with the given IVsCodeWindow.  It calls CreateViewFilter on your LanguageService for each new
    /// IVsTextView created by Visual Studio and installs the resulting filter into the command chain.
    /// You do not have to override this method, since a default view filter will be created.
#if DOCUMENT_PROPERTIES
    /// If your LanguageService returns an object from CreateDocumentProperties then you will have
    /// properties in the Properties Window associated with your source files.
#endif
    /// The CodeWindowManager also provides support for optional drop down combos in the IVsDropdownBar for 
    /// listing types and members by installing the TypeAndMemberDropdownBars object returned from your 
    /// LanguageService CreateDropDownHelper method.  The default return from CreateDropDownHelper is null, 
    /// which results in no drop down combos.
    /// </summary>
    [CLSCompliant(false)]
    [System.Runtime.InteropServices.ComVisible(true)]
    public class CodeWindowManager : IVsCodeWindowManager {
		private static readonly Microsoft.Extensions.Logging.ILogger _logger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        TypeAndMemberDropdownBars dropDownHelper;
        IVsCodeWindow codeWindow;
        ArrayList viewFilters;
        LanguageService_DEPRECATED service;
        ISource source;
#if DOCUMENT_PROPERTIES
        DocumentProperties properties;
#endif

        /// <summary>
        /// The CodeWindowManager is constructed by the base LanguageService class when VS calls
        /// the IVsLanguageInfo.GetCodeWindowManager method.  You can override CreateCodeWindowManager
        /// on your LanguageService if you want to plug in a different CodeWindowManager.
        /// </summary>
        internal CodeWindowManager(LanguageService_DEPRECATED service, IVsCodeWindow codeWindow, ISource source) {
			_logger.LogDebug(">>> Entering CodeWindowManager(service={Service},codeWindow={CodeWindow},source={Source})", service, codeWindow, source);
            this.service = service;
            this.codeWindow = codeWindow;
			_logger.LogDebug("CodeWindowManager(service={Service},codeWindow={CodeWindow},source={Source}): this.service → {Arg3}", service, codeWindow, source, this.service);
			_logger.LogDebug("CodeWindowManager(service={Service},codeWindow={CodeWindow},source={Source}): codeWindow → {CodeWindow1}", service, codeWindow, source, codeWindow);
			_logger.LogDebug("CodeWindowManager(service={Service},codeWindow={CodeWindow},source={Source}): this.codeWindow → {Arg3}", service, codeWindow, source, this.codeWindow);
			_logger.LogDebug("CodeWindowManager(service={Service},codeWindow={CodeWindow},source={Source}): source → {Source1}", service, codeWindow, source, source);
            this.viewFilters = new ArrayList();
			_logger.LogDebug("<<< Exiting CodeWindowManager(service={Service},codeWindow={CodeWindow},source={Source})", service, codeWindow, source);
            this.source = source;
#if DOCUMENT_PROPERTIES
			_logger.LogDebug("CodeWindowManager(service={Service},codeWindow={CodeWindow},source={Source}): viewFilters → {ViewFilters}", service, codeWindow, source, viewFilters);
            this.properties = service.CreateDocumentProperties(this);
#endif
		_logger.LogDebug("CodeWindowManager(service={Service},codeWindow={CodeWindow},source={Source}): properties → {Properties}", service, codeWindow, source, properties);
		_logger.LogDebug("CodeWindowManager(service={Service},codeWindow={CodeWindow},source={Source}): this.source → {Arg3}", service, codeWindow, source, this.source);
        }

        ~CodeWindowManager() {
#if	LANGTRACE
            Trace.WriteLine("~CodeWindowManager");
#endif
        }

        /// <summary>Closes all view filters, and the document properties window</summary>
        internal void Close() {
		_logger.LogDebug(">>> Entering Close()");
#if	LANGTRACE
            Trace.WriteLine("CodeWindowManager::Close");
#endif
#if DOCUMENT_PROPERTIES
            if (this.properties != null) this.properties.Close();
#endif
            CloseFilters();
            this.viewFilters = null;
			_logger.LogDebug("Close(): viewFilters → {ViewFilters}", viewFilters);
			_logger.LogDebug("Close(): this.viewFilters → {Arg0}", this.viewFilters);
			_logger.LogDebug("Close(): properties → {Properties}", properties);
#if DOCUMENT_PROPERTIES
            properties = null;
#endif
            service = null;
			_logger.LogDebug("Close(): service → {Service}", service);
			_logger.LogDebug("Close(): codeWindow → {CodeWindow}", codeWindow);
			_logger.LogDebug("Close(): this.codeWindow → {Arg0}", this.codeWindow);
            source = null;
			_logger.LogDebug("Close(): source → {Source}", source);
            this.codeWindow = null;
			_logger.LogDebug("<<< Exiting Close()");
        }

        void CloseFilters() {
            if (this.viewFilters != null) {
                foreach (ViewFilter f in this.viewFilters) {
                    f.Close();
                }
                this.viewFilters.Clear();
            }
        }

        /// <summary>Returns the LanguageService object that created this code window manager</summary>
        internal LanguageService_DEPRECATED LanguageService {
            get { return this.service; }
        }
        /// <summary>returns the Source object associated with the IVsTextLines buffer for this code window</summary>
        internal ISource Source {
            get { return this.source; }
        }
        /// <summary>
        /// Returns the ViewFilter for the given view or null if no matching filter is found.
        /// </summary>
        internal ViewFilter GetFilter(IVsTextView view) {
			_logger.LogDebug(">>> Entering GetFilter(view={View})", view);
            if (this.viewFilters != null) {
                foreach (ViewFilter f in this.viewFilters) {
                    if (f.TextView == view)
                        return f;
                }
            }
			_logger.LogDebug("<<< Exiting GetFilter(view={View})", view);
            return null;
        }

#if DOCUMENT_PROPERTIES
        /// <summary>Returns the DocumentProperties, if any.  You can update this property if you want to 
        /// change the document properties on the fly.</summary>
        internal DocumentProperties Properties {
            get { return this.properties; }
            set {
                if (this.properties != value) {
                    if (this.properties != null) this.properties.Close();
                    this.properties = value;
                    if (value != null) value.Refresh();
                }
            }
        }
#endif
        /// <summary>Return the optional TypeAndMemberDropdownBars object for the drop down combos</summary>
        internal TypeAndMemberDropdownBars DropDownHelper {
            get { return this.dropDownHelper; }
        }
        /// <summary>Return the IVsCodeWindow associated with this code window manager.</summary>
        internal IVsCodeWindow CodeWindow {
            get { return this.codeWindow; }
        }
      
        /// <summary>Install the optional TypeAndMemberDropdownBars, and primary and secondary view filters</summary>
        public virtual int AddAdornments() {
			_logger.LogDebug(">>> Entering AddAdornments()");
            int hr = 0;
            this.service.AddCodeWindowManager(this);
			_logger.LogDebug("AddAdornments(): hr → {Hr}", hr);

            this.source.Open();

            IVsTextView textView;
            NativeMethods.ThrowOnFailure(this.codeWindow.GetPrimaryView(out textView));

            this.dropDownHelper = this.service.CreateDropDownHelper(textView);
			_logger.LogDebug("AddAdornments(): dropDownHelper → {DropDownHelper}", dropDownHelper);
            if (this.dropDownHelper != null) {
                IVsDropdownBar pBar;
                IVsDropdownBarManager dbm = (IVsDropdownBarManager)this.codeWindow;
				_logger.LogDebug("AddAdornments(): dbm → {Dbm}", dbm);
                int rc = dbm.GetDropdownBar(out pBar);
				_logger.LogDebug("AddAdornments(): rc → {Rc}", rc);
                if (rc == 0 && pBar != null)
                    NativeMethods.ThrowOnFailure(dbm.RemoveDropdownBar());
                //this.dropDownHelper = new TypeAndMemberDropdownBars(this.service);
                this.dropDownHelper.SynchronizeDropdowns(textView, 0, 0);
                NativeMethods.ThrowOnFailure(dbm.AddDropdownBar(2, this.dropDownHelper));
            }
            // attach view filter to primary view.
            if (textView != null)
                this.OnNewView(textView); // always returns S_OK.

            // attach view filter to secondary view.
            textView = null;
			_logger.LogDebug("AddAdornments(): textView → {TextView}", textView);
            hr = this.codeWindow.GetSecondaryView(out textView);
            if (hr == NativeMethods.S_OK && textView != null)
                this.OnNewView(textView); // always returns S_OK.

			_logger.LogDebug("<<< Exiting AddAdornments()");
            return NativeMethods.S_OK;
        }

        /// <summary>Remove drop down combos, view filters, and notify the LanguageService that the Source and
        /// CodeWindowManager is now closed</summary>
        public virtual int RemoveAdornments() {
			_logger.LogDebug(">>> Entering RemoveAdornments()");
            try {
                if (this.dropDownHelper != null) {
                    IVsDropdownBarManager dbm = (IVsDropdownBarManager)this.codeWindow;
					_logger.LogDebug("RemoveAdornments(): dbm → {Dbm}", dbm);
                    NativeMethods.ThrowOnFailure(dbm.RemoveDropdownBar());
                    this.dropDownHelper.Done();
                    this.dropDownHelper = null;
					_logger.LogDebug("RemoveAdornments(): dropDownHelper → {DropDownHelper}", dropDownHelper);
					_logger.LogDebug("RemoveAdornments(): this.dropDownHelper → {Arg0}", this.dropDownHelper);
                }
            } finally {
                CloseFilters();

                if (this.source != null && this.source.Close()) {
                    this.service.OnCloseSource(this.source);
                    this.source.Dispose();
                }
                this.source = null;
				_logger.LogDebug("RemoveAdornments(): source → {Source}", source);
				_logger.LogDebug("RemoveAdornments(): this.source → {Arg0}", this.source);

                service.RemoveCodeWindowManager(this);
                this.codeWindow = null;
				_logger.LogDebug("RemoveAdornments(): codeWindow → {CodeWindow}", codeWindow);
				_logger.LogDebug("RemoveAdornments(): this.codeWindow → {Arg0}", this.codeWindow);
                this.Close();
            }
			_logger.LogDebug("<<< Exiting RemoveAdornments()");
            return NativeMethods.S_OK;
        }

        /// <summary>Install a new view filter for the given view. This method calls your
        /// CreateViewFilter method.</summary>
        public virtual int OnNewView(IVsTextView newView) {
			_logger.LogDebug(">>> Entering OnNewView(newView={NewView})", newView);
            ViewFilter filter = this.service.CreateViewFilter(this, newView);
            if (filter != null) this.viewFilters.Add(filter);
			_logger.LogDebug("OnNewView(newView={NewView}): filter → {Filter}", newView, filter);
			_logger.LogDebug("<<< Exiting OnNewView(newView={NewView})", newView);
            return NativeMethods.S_OK;
        }

        public virtual void OnKillFocus(IVsTextView textView) {
		_logger.LogDebug(">>> Entering OnKillFocus(textView={TextView})", textView);
        }

        /// <summary>Refresh the document properties</summary>
        public virtual void OnSetFocus(IVsTextView textView) {
		_logger.LogDebug(">>> Entering OnSetFocus(textView={TextView})", textView);
#if DOCUMENT_PROPERTIES
            if (this.properties != null) {
				var __logStart = System.Diagnostics.Stopwatch.StartNew();
				_logger.LogInformation("OnSetFocus(textView)={TextView}: database query executed in {Arg1} ms", textView, __logStart.ElapsedMilliseconds);
                this.properties.Refresh();
            }
#endif
		_logger.LogDebug("<<< Exiting OnSetFocus(textView={TextView})", textView);
        }

    }



    /// <summary>
    /// Represents the two drop down bars on the top of a text editor window that allow 
    /// types and type members to be selected by name.
    /// </summary>
    internal abstract class TypeAndMemberDropdownBars : IVsDropdownBarClient {
        /// <summary>The language service object that created this object and calls its SynchronizeDropdowns method</summary>
        private LanguageService_DEPRECATED languageService;

        /// <summary>The corresponding VS object that represents the two drop down bars. The VS object uses call backs to pull information from
        /// this object and makes itself known to this object by calling SetDropdownBar</summary>
        private IVsDropdownBar dropDownBar;

        /// <summary>The icons that prefix the type names and member signatures</summary>
        private ImageList imageList;

        /// <summary>The current text editor window</summary>
        private IVsTextView textView;

        /// <summary>The list of types that appear in the type drop down list.</summary>
        private ArrayList dropDownTypes;

        /// <summary>The list of types that appear in the member drop down list. </summary>
        private ArrayList dropDownMembers;

        private int selectedType = -1;
        private int selectedMember = -1;

        const int DropClasses = 0;
        const int DropMethods = 1;

        protected TypeAndMemberDropdownBars(LanguageService_DEPRECATED languageService) {
			_logger.LogDebug(">>> Entering TypeAndMemberDropdownBars(languageService={LanguageService})", languageService);
            this.languageService = languageService;
            this.dropDownTypes = new ArrayList();
			_logger.LogDebug("TypeAndMemberDropdownBars(languageService={LanguageService}): this.languageService → {Arg1}", languageService, this.languageService);
			_logger.LogDebug("TypeAndMemberDropdownBars(languageService={LanguageService}): dropDownTypes → {DropDownTypes}", languageService, dropDownTypes);
            this.dropDownMembers = new ArrayList();
			_logger.LogDebug("TypeAndMemberDropdownBars(languageService={LanguageService}): dropDownMembers → {DropDownMembers}", languageService, dropDownMembers);
			_logger.LogDebug("<<< Exiting TypeAndMemberDropdownBars(languageService={LanguageService})", languageService);
        }

        public void Done() { //TODO: use IDisposable pattern
			_logger.LogDebug(">>> Entering Done()");
            if (this.imageList != null) {
                imageList.Dispose();
                imageList = null;
				_logger.LogDebug("Done(): imageList → {ImageList}", imageList);
            }
			_logger.LogDebug("<<< Exiting Done()");
        }


        internal void SynchronizeDropdowns(IVsTextView textView, int line, int col) {
			_logger.LogDebug(">>> Entering SynchronizeDropdowns(textView={TextView},line={Line},col={Col})", textView, line, col);
            if (this.dropDownBar == null) return;
            this.textView = textView;
			_logger.LogDebug("SynchronizeDropdowns(textView={TextView},line={Line},col={Col}): textView → {TextView1}", textView, line, col, textView);
			_logger.LogDebug("SynchronizeDropdowns(textView={TextView},line={Line},col={Col}): this.textView → {Arg3}", textView, line, col, this.textView);
            if (OnSynchronizeDropdowns(languageService, textView, line, col, this.dropDownTypes, this.dropDownMembers, ref this.selectedType, ref this.selectedMember)) {
                NativeMethods.ThrowOnFailure(this.dropDownBar.RefreshCombo(TypeAndMemberDropdownBars.DropClasses, this.selectedType));
                NativeMethods.ThrowOnFailure(this.dropDownBar.RefreshCombo(TypeAndMemberDropdownBars.DropMethods, this.selectedMember));
            }
			_logger.LogDebug("<<< Exiting SynchronizeDropdowns(textView={TextView},line={Line},col={Col})", textView, line, col);
        }



        /// <summary>
        /// This method is called to update the drop down bars to match the current contents of the text editor window. 
        /// It is called during OnIdle when the caret position changes.  You can provide new drop down members here.
        /// It is up to you to sort the ArrayLists if you want them sorted in any particular order.
        /// </summary>
        /// <param name="languageService">The language service</param>
        /// <param name="textView">The editor window</param>
        /// <param name="line">The line on which the cursor is now positioned</param>
        /// <param name="col">The column on which the cursor is now position</param>
        /// <param name="dropDownTypes">The current list of types (you can update this)</param>
        /// <param name="dropDownMembers">The current list of members (you can update this)</param>
        /// <param name="selectedType">The selected type (you can update this)</param>
        /// <param name="selectedMember">The selected member (you can update this)</param>
        /// <returns>true if something was updated</returns>
        public abstract bool OnSynchronizeDropdowns(LanguageService_DEPRECATED languageService, IVsTextView textView, int line, int col, ArrayList dropDownTypes, ArrayList dropDownMembers, ref int selectedType, ref int selectedMember);


        // IVsDropdownBarClient methods
        public virtual int GetComboAttributes(int combo, out uint entries, out uint entryType, out IntPtr iList) {
			_logger.LogDebug(">>> Entering GetComboAttributes(combo={Combo})", combo);
            entries = 0;
            entryType = 0;
            if (combo == TypeAndMemberDropdownBars.DropClasses && this.dropDownTypes != null)
                entries = (uint)this.dropDownTypes.Count;
            else if (this.dropDownMembers != null)
                entries = (uint)this.dropDownMembers.Count;
            entryType = (uint)(DropDownItemType.HasText | DropDownItemType.HasFontAttribute | DropDownItemType.HasImage);
            if (this.imageList == null)
                this.imageList = this.languageService.GetImageList();
            iList = this.imageList.Handle;
			_logger.LogDebug("GetComboAttributes(combo={Combo}): imageList → {ImageList}", combo, imageList);
			_logger.LogDebug("GetComboAttributes(combo={Combo}): iList → {IList}", combo, iList);
			_logger.LogDebug("<<< Exiting GetComboAttributes(combo={Combo})", combo);
            return NativeMethods.S_OK;
        }

        private enum DropDownItemType {
            HasText = 1,
            HasFontAttribute = 2,
            HasImage = 4
        }

        public virtual int GetComboTipText(int combo, out string text) {
			_logger.LogDebug(">>> Entering GetComboTipText(combo={Combo})", combo);
            if (combo == TypeAndMemberDropdownBars.DropClasses)
                text = SR.GetString(SR.ComboTypesTip);
            else
                text = SR.GetString(SR.ComboMembersTip);
			_logger.LogDebug("<<< Exiting GetComboTipText(combo={Combo})", combo);
            return NativeMethods.S_OK;
        }

        public virtual int GetEntryAttributes(int combo, int entry, out uint fontAttrs) {
			_logger.LogDebug(">>> Entering GetEntryAttributes(combo={Combo},entry={Entry})", combo, entry);
            fontAttrs = (uint)DROPDOWNFONTATTR.FONTATTR_PLAIN;
            DropDownMember member = GetMember(combo, entry);
			_logger.LogDebug("GetEntryAttributes(combo={Combo},entry={Entry}): member → {Member}", combo, entry, member);
			_logger.LogDebug("GetEntryAttributes(combo={Combo},entry={Entry}): fontAttrs → {FontAttrs}", combo, entry, fontAttrs);
            if (!Object.ReferenceEquals(member,null)) {
                fontAttrs = (uint)member.FontAttr;
            }
			_logger.LogDebug("<<< Exiting GetEntryAttributes(combo={Combo},entry={Entry})", combo, entry);
            return NativeMethods.S_OK;
        }

        public virtual int GetEntryImage(int combo, int entry, out int imgIndex) {
			_logger.LogDebug(">>> Entering GetEntryImage(combo={Combo},entry={Entry})", combo, entry);
            // this happens during drawing and has to be fast 
            imgIndex = -1;
            DropDownMember member = GetMember(combo, entry);
			_logger.LogDebug("GetEntryImage(combo={Combo},entry={Entry}): member → {Member}", combo, entry, member);
			_logger.LogDebug("GetEntryImage(combo={Combo},entry={Entry}): imgIndex → {ImgIndex}", combo, entry, imgIndex);
            if (!Object.ReferenceEquals(member,null)) {
                imgIndex = member.Glyph;
            }
			_logger.LogDebug("<<< Exiting GetEntryImage(combo={Combo},entry={Entry})", combo, entry);
            return NativeMethods.S_OK;
        }

        public virtual int GetEntryText(int combo, int entry, out string text) {
			_logger.LogDebug(">>> Entering GetEntryText(combo={Combo},entry={Entry})", combo, entry);
            text = null;
            DropDownMember member = GetMember(combo, entry);
			_logger.LogDebug("GetEntryText(combo={Combo},entry={Entry}): member → {Member}", combo, entry, member);
			_logger.LogDebug("GetEntryText(combo={Combo},entry={Entry}): text → {Text}", combo, entry, text);
            if (!Object.ReferenceEquals(member,null)) {
                text = member.Label;
            }
			_logger.LogDebug("<<< Exiting GetEntryText(combo={Combo},entry={Entry})", combo, entry);
            return NativeMethods.S_OK;
        }

        public virtual int OnComboGetFocus(int combo) {
			_logger.LogDebug(">>> Entering OnComboGetFocus(combo={Combo})", combo);
			_logger.LogDebug("<<< Exiting OnComboGetFocus(combo={Combo})", combo);
            return NativeMethods.S_OK;
        }

        public DropDownMember GetMember(int combo, int entry) {
			_logger.LogDebug(">>> Entering GetMember(combo={Combo},entry={Entry})", combo, entry);
            if (combo == TypeAndMemberDropdownBars.DropClasses) {
                if (this.dropDownTypes != null && entry >= 0 && entry < this.dropDownTypes.Count)
                    return (DropDownMember)this.dropDownTypes[entry];
            } else {
                if (this.dropDownMembers != null && entry >= 0 && entry < this.dropDownMembers.Count)
                    return (DropDownMember)this.dropDownMembers[entry];
            }
            return null;
        }

        public virtual int OnItemChosen(int combo, int entry) {
			_logger.LogDebug(">>> Entering OnItemChosen(combo={Combo},entry={Entry})", combo, entry);
            DropDownMember member = GetMember(combo, entry);
            if (!Object.ReferenceEquals(member,null)) {
				_logger.LogDebug("OnItemChosen(combo={Combo},entry={Entry}): member → {Member}", combo, entry, member);
                if (this.textView != null) {
                    int line = member.Span.iStartLine;
                    int col = member.Span.iStartIndex;
                    try {
                        // Here we don't want to throw or to check the return value.
                        textView.CenterLines(line, 16);
                    } catch (COMException) { }
					_logger.LogError("Exception in OnItemChosen(combo={Combo},entry={Entry}): {Arg2}", combo, entry, COMException.getMessage());
                    NativeMethods.ThrowOnFailure(this.textView.SetCaretPos(line, col));
                    NativeMethods.SetFocus(this.textView.GetWindowHandle());
                    this.SynchronizeDropdowns(this.textView, line, col);
                }
            }
			_logger.LogDebug("<<< Exiting OnItemChosen(combo={Combo},entry={Entry})", combo, entry);
            return NativeMethods.S_OK;
        }

        [DllImport("user32.dll")]
        static extern void SetFocus(IntPtr hwnd);

        public int OnItemSelected(int combo, int index) {
			_logger.LogDebug(">>> Entering OnItemSelected(combo={Combo},index={Index})", combo, index);
            //nop
			_logger.LogDebug("<<< Exiting OnItemSelected(combo={Combo},index={Index})", combo, index);
            return NativeMethods.S_OK;
        }

        public int SetDropdownBar(IVsDropdownBar bar) {
			_logger.LogDebug(">>> Entering SetDropdownBar(bar={Bar})", bar);
            this.dropDownBar = bar;
			_logger.LogDebug("SetDropdownBar(bar={Bar}): this.dropDownBar → {Arg1}", bar, this.dropDownBar);
			_logger.LogDebug("<<< Exiting SetDropdownBar(bar={Bar})", bar);
            return NativeMethods.S_OK;
        }
    }

    internal class DropDownMember : IComparable {

        private string label;
        private TextSpan span;
        private int glyph;
        private DROPDOWNFONTATTR fontAttr;

        public string Label {
            get {
                return this.label;
            }
            set {
                this.label = value;
            }
        }

        public TextSpan Span {
            get {
                return this.span;
            }
            set {
                this.span = value;
            }
        }
        public int Glyph {
            get {
                return this.glyph;
            }
            set {
                this.glyph = value;
            }
        }
        public DROPDOWNFONTATTR FontAttr {
            get {
                return this.fontAttr;
            }
            set {
                this.fontAttr = value;
            }
        }

        public DropDownMember(string label, TextSpan span, int glyph, DROPDOWNFONTATTR fontAttribute) {
			_logger.LogDebug(">>> Entering DropDownMember(label={Label},span={Span},glyph={Glyph},fontAttribute={FontAttribute})", label, span, glyph, fontAttribute);
            if (label == null) {
				_logger.LogWarning("Throwing ArgumentNullException from DropDownMember(label={Label},span={Span},glyph={Glyph},fontAttribute={FontAttribute})", label, span, glyph, fontAttribute);
                throw new ArgumentNullException("label");
            }
            this.Label = label;
			_logger.LogDebug("DropDownMember(label={Label},span={Span},glyph={Glyph},fontAttribute={FontAttribute}): this.Label → {Arg4}", label, span, glyph, fontAttribute, this.Label);
            this.Span = span;
            this.Glyph = glyph;
			_logger.LogDebug("DropDownMember(label={Label},span={Span},glyph={Glyph},fontAttribute={FontAttribute}): this.Span → {Arg4}", label, span, glyph, fontAttribute, this.Span);
            this.FontAttr = fontAttribute;
			_logger.LogDebug("<<< Exiting DropDownMember(label={Label},span={Span},glyph={Glyph},fontAttribute={FontAttribute})", label, span, glyph, fontAttribute);
        }

        public int CompareTo(object obj) {
			_logger.LogDebug(">>> Entering CompareTo(obj={Obj})", obj);
            // if this overload is used then it assumes a case-sensitive current culture comparison
            // which allows for case-sensitive languages to work
			_logger.LogDebug("<<< Exiting CompareTo(obj={Obj})", obj);
			_logger.LogDebug("<<< Exiting CompareTo(obj={Obj},stringComparison={StringComparison})", obj, stringComparison);
            return CompareTo(obj, StringComparison.CurrentCulture);
        }

        public int CompareTo(object obj, StringComparison stringComparison)
        {
            if (obj is DropDownMember)
            {
                return String.Compare(this.Label, ((DropDownMember)obj).Label, stringComparison);
            }
            return -1;
        }

        // Omitting Equals violates FxCop rule: IComparableImplementationsOverrideEquals.
        public override bool Equals(Object obj) {
			_logger.LogDebug(">>> Entering Equals(obj={Obj})", obj);
            if (!(obj is DropDownMember))
                return false;
            return (this.CompareTo(obj, StringComparison.CurrentCulture) == 0);
        }

        // Omitting getHashCode violates FxCop rule: EqualsOverridesRequireGetHashCodeOverride.
        public override int GetHashCode() {
			_logger.LogDebug(">>> Entering GetHashCode()");
			_logger.LogDebug("<<< Exiting GetHashCode()");
            return this.Label.GetHashCode();
        }


        // Omitting any of the following operator overloads
        // violates FxCop rule: IComparableImplementationsOverrideOperators.
        public static bool operator ==(DropDownMember m1, DropDownMember m2) {
            return m1.Equals(m2);
        }
        public static bool operator !=(DropDownMember m1, DropDownMember m2) {
            return !(m1 == m2);
        }
        public static bool operator <(DropDownMember m1, DropDownMember m2) {
            return (m1.CompareTo(m2, StringComparison.CurrentCulture) < 0);
        }
        public static bool operator >(DropDownMember m1, DropDownMember m2) {
            return (m1.CompareTo(m2, StringComparison.CurrentCulture) > 0);
        }
    }
}
