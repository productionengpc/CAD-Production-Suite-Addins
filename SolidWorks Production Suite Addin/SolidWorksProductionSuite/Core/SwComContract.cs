using System;
using System.Runtime.InteropServices;

namespace SolidWorksProductionSuite.Core
{
    /// <summary>
    /// Official SOLIDWORKS published add-in COM interface (IID from swpublished.tlb).
    /// Defining this exact COM contract directly makes the add-in 100% version-independent
    /// across SOLIDWORKS 2020 - 2026+ with zero external interop DLL dependencies.
    /// </summary>
    [ComImport]
    [Guid("DA306A0D-EAC5-4406-8610-B1DA805D9270")]
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface ISwAddin
    {
        [DispId(1)]
        bool ConnectToSW([MarshalAs(UnmanagedType.IDispatch)] object ThisSW, int Cookie);

        [DispId(2)]
        bool DisconnectFromSW();
    }

    /// <summary>
    /// Standard SOLIDWORKS API numeric constants (swconst) so the suite works cleanly via late-bound COM.
    /// </summary>
    public static class SwConst
    {
        // swDocumentTypes_e
        public const int swDocNONE = 0;
        public const int swDocPART = 1;
        public const int swDocASSEMBLY = 2;
        public const int swDocDRAWING = 3;

        // swCommandItemType_e
        public const int swMenuItem = 1;
        public const int swToolbarItem = 2;

        // swCommandTabButtonTextDisplay_e
        public const int swCommandTabButton_NoText = 1;
        public const int swCommandTabButton_TextHorizontal = 2;
        public const int swCommandTabButton_TextBelow = 4;

        // swCommandTabButtonFlyoutStyle_e
        public const int swCommandTabButton_NoFlyout = 1;

        // swComponentSuppressionState_e
        public const int swComponentSuppressed = 0;
        public const int swComponentLightweight = 1;
        public const int swComponentFullyResolved = 2;

        // swCustomInfoGetResult_e / Add3 options
        public const int swCustomInfoText = 30;
        public const int swCustomPropertyDeleteAndAdd = 1;

        // swSaveAsVersion_e / swSaveAsOptions_e
        public const int swSaveAsCurrentVersion = 0;
        public const int swSaveAsOptions_Silent = 1;
        public const int swSaveAsOptions_Copy = 2;

        // ExportToDWG2 options bitmask (Sheet Metal Flat Pattern):
        // bit 0 (1)=Geometry, bit 1 (2)=Hidden edges, bit 2 (4)=Bend lines, bit 3 (8)=Sketches,
        // bit 4 (16)=Merge coplanar, bit 5 (32)=Library features, bit 6 (64)=Forming tools, bit 11 (2048)=Bounding box
        public const int swExportFlatPattern_GeometryAndBends = 1 | 4;

        // swMessageBoxIcon_e / swMessageBoxBtn_e
        public const int swMbInformation = 2;
        public const int swMbWarning = 1;
        public const int swMbStop = 3;
        public const int swMbOk = 2;
    }
}
