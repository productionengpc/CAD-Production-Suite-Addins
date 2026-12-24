using System;
using System.Reflection;
using System.Runtime.InteropServices;

namespace SolidWorksProductionSuite.Core
{
    /// <summary>
    /// Direct IDispatch late-binding helper using Type.InvokeMember (GetIDsOfNames + Invoke).
    /// Avoids C# dynamic / System.Dynamic.ComBinder, which calls IDispatch::GetTypeInfo() and
    /// fails on SOLIDWORKS MFC COM objects with 0x8002802B (TYPE_E_ELEMENTNOTFOUND).
    /// </summary>
    public static class SwCom
    {
        public static object Call(object target, string name, params object[] args)
        {
            if (target == null) return null;
            return target.GetType().InvokeMember(
                name,
                BindingFlags.InvokeMethod | BindingFlags.OptionalParamBinding,
                null,
                target,
                args != null && args.Length > 0 ? args : null);
        }

        public static object CallRef(object target, string name, object[] args, params int[] byRefIndices)
        {
            if (target == null) return null;
            ParameterModifier[] mods = null;
            if (args != null && args.Length > 0 && byRefIndices != null && byRefIndices.Length > 0)
            {
                var pm = new ParameterModifier(args.Length);
                foreach (int idx in byRefIndices)
                {
                    if (idx >= 0 && idx < args.Length) pm[idx] = true;
                }
                mods = new[] { pm };
            }
            return target.GetType().InvokeMember(
                name,
                BindingFlags.InvokeMethod | BindingFlags.OptionalParamBinding,
                null,
                target,
                args,
                mods,
                null,
                null);
        }

        public static object Get(object target, string name)
        {
            if (target == null) return null;
            return target.GetType().InvokeMember(
                name,
                BindingFlags.GetProperty | BindingFlags.InvokeMethod,
                null,
                target,
                null);
        }

        public static object GetIndexed(object target, string name, params object[] indexArgs)
        {
            if (target == null) return null;
            return target.GetType().InvokeMember(
                name,
                BindingFlags.GetProperty,
                null,
                target,
                indexArgs);
        }

        public static void Set(object target, string name, object value)
        {
            if (target == null) return;
            target.GetType().InvokeMember(
                name,
                BindingFlags.SetProperty,
                null,
                target,
                new[] { value });
        }
    }

    /// <summary>
    /// Official SOLIDWORKS published add-in COM interface (IID from swpublished.tlb).
    /// Defining this exact COM contract directly makes the add-in 100% version-independent
    /// across SOLIDWORKS 2020 - 2026+ with zero external interop DLL dependencies.
    /// </summary>
    [ComImport]
    [Guid("DA306A0D-EAC5-4406-8610-B1DA805D9270")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ISwAddin
    {
        bool ConnectToSW([In, MarshalAs(UnmanagedType.IDispatch)] object ThisSW, [In] int Cookie);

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
        public const int swCommandTabButton_TextBelow = 2;
        public const int swCommandTabButton_TextHorizontal = 4;

        // swCommandTabButtonFlyoutStyle_e
        public const int swCommandTabButton_NoFlyout = 8;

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
        public const int swMbWarning = 1;
        public const int swMbInformation = 2;
        public const int swMbStop = 4;
        public const int swMbOk = 2;

        // swFeatureTreeFolderType_e
        public const int swFeatureTreeFolder_EmptyBefore = 1;
        public const int swFeatureTreeFolder_Containing = 2;

        // swUserPreferenceStringValue_e / swDwgPaperSizes_e
        public const int swDefaultTemplateDrawing = 10;
        public const int swDwgPaperA3size = 8;
        public const int swSelectOptionDefault = 0;
    }
}
