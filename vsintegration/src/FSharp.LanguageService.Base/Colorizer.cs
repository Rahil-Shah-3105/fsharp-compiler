// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

using Microsoft.VisualStudio.TextManager.Interop;
using System;
using System.Collections;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Drawing;
using Microsoft.Extensions.Logging;

namespace Microsoft.VisualStudio.FSharp.LanguageService
{

    [CLSCompliant(false)]
    [System.Runtime.InteropServices.ComVisible(true)]
    public abstract class Colorizer : IVsColorizer
    {
        int suspended;

        internal Colorizer() { }

        public abstract void CloseColorizer();

        public virtual int GetStateMaintenanceFlag(out int flag)
        {
			_logger.LogDebug(">>> Entering GetStateMaintenanceFlag()");
            flag = 1;
			_logger.LogDebug("GetStateMaintenanceFlag(): flag → {Flag}", flag);
			_logger.LogDebug("<<< Exiting GetStateMaintenanceFlag()");
            return NativeMethods.S_OK;
        }

        public abstract int GetStartState(out int start);
        public abstract int GetStateAtEndOfLine(int line, int length, IntPtr ptr, int state);
        public abstract int ColorizeLine(int line, int length, IntPtr ptr, int state, uint[] attrs);
        internal abstract TokenInfo[] GetLineInfo(IVsTextLines buffer, int line, IVsTextColorState colorState);

        public virtual void Suspend()
        {
			_logger.LogDebug(">>> Entering Suspend()");
            suspended++;
			_logger.LogDebug("<<< Exiting Suspend()");
        }

        public virtual void Resume()
        {
			_logger.LogDebug(">>> Entering Resume()");
            suspended--;
            Debug.Assert(suspended >= 0);
			_logger.LogDebug("<<< Exiting Resume()");
        }

    }

#if COLORABLE_ITEM
    [CLSCompliant(false)]
    [System.Runtime.InteropServices.ComVisible(true)]
    public class ColorableItem : IVsColorableItem, IVsHiColorItem, IVsMergeableUIItem {
		private static readonly Microsoft.Extensions.Logging.ILogger _logger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        string name, displayName;
        COLORINDEX foreColor, backColor;
        Color hiForeColor, hiBackColor;
        FONTFLAGS fontFlags;

        internal ColorableItem(string name, string displayName, COLORINDEX foreColor, COLORINDEX backColor, Color hiForeColor, Color hiBackColor, FONTFLAGS fontFlags) {
			_logger.LogDebug(">>> Entering ColorableItem(name={Name},displayName={DisplayName},foreColor={ForeColor},backColor={BackColor},hiForeColor={HiForeColor},hiBackColor={HiBackColor},fontFlags={FontFlags})", name, displayName, foreColor, backColor, hiForeColor, hiBackColor, fontFlags);
            this.name = name;
            this.displayName = displayName;
			_logger.LogDebug("ColorableItem(name={Name},displayName={DisplayName},foreColor={ForeColor},backColor={BackColor},hiForeColor={HiForeColor},hiBackColor={HiBackColor},fontFlags={FontFlags}): this.name → {Arg7}", name, displayName, foreColor, backColor, hiForeColor, hiBackColor, fontFlags, this.name);
			_logger.LogDebug("ColorableItem(name={Name},displayName={DisplayName},foreColor={ForeColor},backColor={BackColor},hiForeColor={HiForeColor},hiBackColor={HiBackColor},fontFlags={FontFlags}): this.displayName → {Arg7}", name, displayName, foreColor, backColor, hiForeColor, hiBackColor, fontFlags, this.displayName);
			_logger.LogDebug("ColorableItem(name={Name},displayName={DisplayName},foreColor={ForeColor},backColor={BackColor},hiForeColor={HiForeColor},hiBackColor={HiBackColor},fontFlags={FontFlags}): backColor → {BackColor1}", name, displayName, foreColor, backColor, hiForeColor, hiBackColor, fontFlags, backColor);
            this.foreColor = foreColor;
            this.backColor = backColor;
            this.fontFlags = fontFlags;
			_logger.LogDebug("ColorableItem(name={Name},displayName={DisplayName},foreColor={ForeColor},backColor={BackColor},hiForeColor={HiForeColor},hiBackColor={HiBackColor},fontFlags={FontFlags}): foreColor → {ForeColor1}", name, displayName, foreColor, backColor, hiForeColor, hiBackColor, fontFlags, foreColor);
			_logger.LogDebug("ColorableItem(name={Name},displayName={DisplayName},foreColor={ForeColor},backColor={BackColor},hiForeColor={HiForeColor},hiBackColor={HiBackColor},fontFlags={FontFlags}): this.foreColor → {Arg7}", name, displayName, foreColor, backColor, hiForeColor, hiBackColor, fontFlags, this.foreColor);
            this.hiForeColor = hiForeColor;
            this.hiBackColor = hiBackColor;
			_logger.LogDebug("ColorableItem(name={Name},displayName={DisplayName},foreColor={ForeColor},backColor={BackColor},hiForeColor={HiForeColor},hiBackColor={HiBackColor},fontFlags={FontFlags}): this.backColor → {Arg7}", name, displayName, foreColor, backColor, hiForeColor, hiBackColor, fontFlags, this.backColor);
			_logger.LogDebug("<<< Exiting ColorableItem(name={Name},displayName={DisplayName},foreColor={ForeColor},backColor={BackColor},hiForeColor={HiForeColor},hiBackColor={HiBackColor},fontFlags={FontFlags})", name, displayName, foreColor, backColor, hiForeColor, hiBackColor, fontFlags);
        }

        public virtual int GetDefaultColors(COLORINDEX[] foreColor, COLORINDEX[] backColor) {
			_logger.LogDebug(">>> Entering GetDefaultColors(foreColor={ForeColor},backColor={BackColor})", foreColor, backColor);
            if (foreColor != null) foreColor[0] = this.foreColor;
            if (backColor != null) backColor[0] = this.backColor;
			_logger.LogDebug("<<< Exiting GetDefaultColors(foreColor={ForeColor},backColor={BackColor})", foreColor, backColor);
            return NativeMethods.S_OK;
        }
        public virtual int GetDefaultFontFlags(out uint fontFlags) {
			_logger.LogDebug(">>> Entering GetDefaultFontFlags()");
            fontFlags = (uint)this.fontFlags;
			_logger.LogDebug("GetDefaultFontFlags(): fontFlags → {FontFlags}", fontFlags);
			_logger.LogDebug("<<< Exiting GetDefaultFontFlags()");
            return NativeMethods.S_OK;
        }
        public virtual int GetDisplayName(out string name) {
			_logger.LogDebug(">>> Entering GetDisplayName()");
            name = this.displayName;
			_logger.LogDebug("GetDisplayName(): name → {Name}", name);
			_logger.LogDebug("<<< Exiting GetDisplayName()");
            return NativeMethods.S_OK;
        }

        public virtual int GetColorData(int cdElement, out uint crColor) 
        {
			_logger.LogDebug(">>> Entering GetColorData(cdElement={CdElement})", cdElement);
            crColor = 0;

			_logger.LogDebug("GetColorData(cdElement={CdElement}): crColor → {CrColor}", cdElement, crColor);
            switch (cdElement) 
            {
                case (int)__tagVSCOLORDATA.CD_FOREGROUND: 
                    {
                        if (!this.hiForeColor.IsEmpty) 
                        {
                            crColor = ColorToRgb(this.hiForeColor);
                            return NativeMethods.S_OK;
                        }
                        break;
                    }
                case (int)__tagVSCOLORDATA.CD_BACKGROUND: 
                    {
                        if (!this.hiBackColor.IsEmpty) 
                        {
                            crColor = ColorToRgb(this.hiBackColor);
                            return NativeMethods.S_OK;
                        }
                        break;
                    }
                default:
			_logger.LogDebug("<<< Exiting GetColorData(cdElement={CdElement})", cdElement);
                    return NativeMethods.E_FAIL;
            }

            return NativeMethods.E_FAIL;
        }

        private uint ColorToRgb(Color color) 
        {
			_logger.LogDebug(">>> Entering ColorToRgb(color={Color})", color);
            byte red = (byte)color.R;
            short green = (short)(byte)color.G;
			_logger.LogDebug("ColorToRgb(color={Color}): green → {Green}", color, green);
            int blue = (byte)color.B;
			_logger.LogDebug("ColorToRgb(color={Color}): blue → {Blue}", color, blue);
			_logger.LogDebug("ColorToRgb(color={Color}): red → {Red}", color, red);

			_logger.LogDebug("<<< Exiting ColorToRgb(color={Color})", color);
            return (uint)(red | (green << 8) | (blue << 16));
        }


        public virtual int GetCanonicalName(out string name) {
			_logger.LogDebug(">>> Entering GetCanonicalName()");
            name = this.name;
			_logger.LogDebug("GetCanonicalName(): name → {Name}", name);
			_logger.LogDebug("<<< Exiting GetCanonicalName()");
            return NativeMethods.S_OK;
        }

        public virtual int GetDescription(out string desc) {
			_logger.LogDebug(">>> Entering GetDescription()");
            // The reason this is not implemented is because the core text editor
            // doesn't use it.
            desc = null;
			_logger.LogDebug("GetDescription(): desc → {Desc}", desc);
			_logger.LogDebug("<<< Exiting GetDescription()");
            return NativeMethods.E_NOTIMPL;
        }

        public virtual int GetMergingPriority(out int priority) {
			_logger.LogDebug(">>> Entering GetMergingPriority()");
            priority = -1;
			_logger.LogDebug("GetMergingPriority(): priority → {Priority}", priority);
			_logger.LogDebug("<<< Exiting GetMergingPriority()");
            return NativeMethods.E_NOTIMPL;
        }

    }
#endif

}
