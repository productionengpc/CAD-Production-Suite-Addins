using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Inventor;
using InventorProductionSuite.Core;
using InventorProductionSuite.Modules.DfmChecker;
using InventorProductionSuite.Modules.DrawingAuditor;
using InventorProductionSuite.Modules.DxfEtchMarker;
using InventorProductionSuite.Modules.EcoComparator;
using InventorProductionSuite.Modules.PackingCg;
using InventorProductionSuite.Modules.PemHoleValidator;
using InventorProductionSuite.Modules.PressBrakePlanner;
using InventorProductionSuite.Modules.ProductionBom;
using InventorProductionSuite.Modules.PropertiesManager;
using InventorProductionSuite.Modules.ReleasePackager;
using InventorProductionSuite.Modules.SheetNesting;
using InventorProductionSuite.Modules.ShopTraveler;
using InventorProductionSuite.Modules.SwShortcuts;
using InventorProductionSuite.Modules.WeldmentKitting;
using SheetMetalBendSequenceAddin;
using SheetMetalDxfAddin;

namespace InventorProductionSuite;

/// <summary>
/// Unified Autodesk Inventor 2025+ COM Add-in entry point for the Design &amp; Production Suite.
/// Combines all Sheet Metal DXF Export, Bend Sequence &amp; Barlow Drawings, DFM Checker,
/// Bulk iProperties &amp; Routing, Production BOM &amp; Costing, 2D Sheet Nesting,
/// Weldment/Hardware Kitting, and One-Click Production Release Packager into ONE ribbon tab.
/// </summary>
[ComVisible(true)]
[Guid("C2D9F4A1-8B3E-47F2-9A61-5E0D3C7B8214")]
public sealed class StandardAddInServer : ApplicationAddInServer
{
    public const string ClientId = "{C2D9F4A1-8B3E-47F2-9A61-5E0D3C7B8214}";

    private Inventor.Application? _inventorApp;
    private UserInterfaceEvents? _uiEvents;

    // Panel 1: Sheet Metal & Laser (Integrated from DXF Export + Bend Sequence + Laser Etch)
    private ButtonDefinition? _btnExportFlatDxf;
    private ButtonDefinition? _btnBatchExportDxf;
    private ButtonDefinition? _btnLaserEtchDxf;
    private ButtonDefinition? _btnBendSequence;
    private ButtonDefinition? _btnBatchBendDrawings;
    private ButtonDefinition? _btnSaveDrawingPdf;
    private ButtonDefinition? _btnGroupByThickness;

    // Panel 2: Quality, DFM & Audits
    private ButtonDefinition? _btnDfmCheck;
    private ButtonDefinition? _btnPemHoleCheck;
    private ButtonDefinition? _btnDrawingAudit;

    // Panel 3: Engineering Data & ECO
    private ButtonDefinition? _btnBulkProperties;
    private ButtonDefinition? _btnEcoDiff;

    // Panel 4: BOM, Costing, Nesting & Planning
    private ButtonDefinition? _btnProductionBom;
    private ButtonDefinition? _btnSheetNesting;
    private ButtonDefinition? _btnWeldmentKit;
    private ButtonDefinition? _btnBrakePlanner;

    // Panel 5: Shop Floor, Shipping & Release
    private ButtonDefinition? _btnShopTravelers;
    private ButtonDefinition? _btnPackingCg;
    private ButtonDefinition? _btnReleasePack;

    // Panel 6: Productivity (SolidWorks-Style Mouse Gestures, S-Key Bar & Shortcuts)
    private ButtonDefinition? _btnSwShortcuts;
    private MouseKeyboardHookService? _shortcutHookService;

    public void Activate(ApplicationAddInSite addInSiteObject, bool firstTime)
    {
        try
        {
            _inventorApp = addInSiteObject.Application;
            SuiteLogger.Info($"Activating Design & Production Suite v1.0.0 (firstTime={firstTime}, Inventor={_inventorApp.SoftwareVersion.DisplayName}).");

            ControlDefinitions defs = _inventorApp.CommandManager.ControlDefinitions;

            // --- Create Button Definitions with crisp 16x16 & 32x32 procedural icons ---
            _btnExportFlatDxf = CreateButton(defs, "Export Flat\nDXF", "IPS:ExportFlatDxf",
                CommandTypesEnum.kFileOperationsCmdType,
                "Export active Sheet Metal flat pattern to a laser-ready DXF with bend-line V-notches.",
                () => SheetMetalDxfAddin.PictureDispConverter.CreateSingleExportIcon(16),
                () => SheetMetalDxfAddin.PictureDispConverter.CreateSingleExportIcon(32));

            _btnBatchExportDxf = CreateButton(defs, "Batch Export\nDXF", "IPS:BatchExportDxf",
                CommandTypesEnum.kFileOperationsCmdType,
                "Batch export all Sheet Metal parts in the active assembly to laser-ready DXF files.",
                () => SheetMetalDxfAddin.PictureDispConverter.CreateBatchExportIcon(16),
                () => SheetMetalDxfAddin.PictureDispConverter.CreateBatchExportIcon(32));

            _btnGroupByThickness = CreateButton(defs, "Group by\nThickness", "IPS:GroupByThickness",
                CommandTypesEnum.kShapeEditCmdType,
                "Automatically organize Sheet Metal parts into Model Browser folders grouped by sheet thickness.",
                () => SheetMetalDxfAddin.PictureDispConverter.CreateGroupByThicknessIcon(16),
                () => SheetMetalDxfAddin.PictureDispConverter.CreateGroupByThicknessIcon(32));

            _btnBendSequence = CreateButton(defs, "Bend Sequence\n& Drawing", "IPS:BendSequenceDrawing",
                CommandTypesEnum.kNonShapeEditCmdType,
                "Predict press-brake bend sequence for the active Sheet Metal part and generate a Barlow manufacturing drawing.",
                () => SheetMetalBendSequenceAddin.PictureDispConverter.CreateBendSequenceIcon(16),
                () => SheetMetalBendSequenceAddin.PictureDispConverter.CreateBendSequenceIcon(32));

            _btnBatchBendDrawings = CreateButton(defs, "Batch Bend\nDrawings", "IPS:BatchBendDrawings",
                CommandTypesEnum.kNonShapeEditCmdType,
                "Predict bend sequences and generate Barlow manufacturing drawings for all Sheet Metal parts in the active assembly.",
                () => SheetMetalBendSequenceAddin.PictureDispConverter.CreateBatchDrawingIcon(16),
                () => SheetMetalBendSequenceAddin.PictureDispConverter.CreateBatchDrawingIcon(32));

            _btnSaveDrawingPdf = CreateButton(defs, "Save Drawing\n& PDF", "IPS:SaveDrawingPdf",
                CommandTypesEnum.kFileOperationsCmdType,
                "Save active drawing with sheet thickness naming and optionally export PDF.",
                () => SheetMetalBendSequenceAddin.PictureDispConverter.CreateBendSequenceIcon(16),
                () => SheetMetalBendSequenceAddin.PictureDispConverter.CreateBendSequenceIcon(32));

            _btnDfmCheck = CreateButton(defs, "DFM & Design\nCheck", "IPS:DfmCheck",
                CommandTypesEnum.kQueryOnlyCmdType,
                "Audit active Part or Assembly for laser hole/t ratio, hole-to-bend distortion, V-die minimum flange, duplicate Part Numbers, out-of-date drawings, and interference.",
                () => SuiteIcons.CreateDfmIcon(16),
                () => SuiteIcons.CreateDfmIcon(32));

            _btnBulkProperties = CreateButton(defs, "iProperties &\nRouting", "IPS:BulkProperties",
                CommandTypesEnum.kNonShapeEditCmdType,
                "Excel-like bulk editor for Part Numbers, Descriptions, Finish/RAL, Process Routes, Revisions, auto-numbering, and Sheet Metal custom iProperty syncing.",
                () => SuiteIcons.CreatePropertiesIcon(16),
                () => SuiteIcons.CreatePropertiesIcon(32));

            _btnProductionBom = CreateButton(defs, "Production BOM\n& Costing", "IPS:ProductionBom",
                CommandTypesEnum.kQueryOnlyCmdType,
                "Generate fabrication BOM, material purchasing rollup, paint surface area, laser/bend metrics, and cost estimate (.xlsx / .csv / .html).",
                () => SuiteIcons.CreateBomIcon(16),
                () => SuiteIcons.CreateBomIcon(32));

            _btnSheetNesting = CreateButton(defs, "2D Sheet\nNesting", "IPS:SheetNesting",
                CommandTypesEnum.kQueryOnlyCmdType,
                "Fast 2D rough sheet nesting by Material & Thickness onto stock sheets with visual preview, sheet counts, utilization %, and scrap estimate.",
                () => SuiteIcons.CreateNestingIcon(16),
                () => SuiteIcons.CreateNestingIcon(32));

            _btnWeldmentKit = CreateButton(defs, "Weldment &\nHardware Kit", "IPS:WeldmentKit",
                CommandTypesEnum.kQueryOnlyCmdType,
                "Structural tube/frame cut-list, 1D stock bar saw nesting, Tube/CNC STEP batch export, and shop-floor fastener/hardware pick-list.",
                () => SuiteIcons.CreateWeldmentKitIcon(16),
                () => SuiteIcons.CreateWeldmentKitIcon(32));

            _btnReleasePack = CreateButton(defs, "One-Click\nRelease Pack", "IPS:ReleasePack",
                CommandTypesEnum.kFileOperationsCmdType,
                "Generate a complete revision-stamped production release folder (DFM Audit, Laser DXFs + Etch, Bend Drawings/PDFs, CNC/Tube STEPs, BOM, 2D Nesting, Job Travelers, Brake Plan & Packing CG).",
                () => SuiteIcons.CreateReleasePackIcon(16),
                () => SuiteIcons.CreateReleasePackIcon(32));

            _btnLaserEtchDxf = CreateButton(defs, "Laser Etch\nDXF Mark", "IPS:LaserEtchDxf",
                CommandTypesEnum.kFileOperationsCmdType,
                "Configure single-line stroke laser engraving (Part ID & UP-side arrow) onto a dedicated ETCH layer or batch-stamp an existing DXF folder.",
                () => SuiteIcons.CreateEtchMarkIcon(16),
                () => SuiteIcons.CreateEtchMarkIcon(32));

            _btnEcoDiff = CreateButton(defs, "ECO Revision\nDiff & Delta", "IPS:EcoDiff",
                CommandTypesEnum.kQueryOnlyCmdType,
                "Save revision baselines, diff Rev A vs Rev B (Added / Removed / Geometry Modified / Qty Changed), and export Delta DXFs for changed parts only.",
                () => SuiteIcons.CreateEcoDiffIcon(16),
                () => SuiteIcons.CreateEcoDiffIcon(32));

            _btnShopTravelers = CreateButton(defs, "Shop Job\nTravelers", "IPS:ShopTravelers",
                CommandTypesEnum.kFileOperationsCmdType,
                "Generate printable A4 Work Order & Routing Traveler cards with scannable Code-128 barcodes and operator/QC sign-off blocks.",
                () => SuiteIcons.CreateTravelerIcon(16),
                () => SuiteIcons.CreateTravelerIcon(32));

            _btnBrakePlanner = CreateButton(defs, "Press-Brake\nCapacity Plan", "IPS:BrakePlanner",
                CommandTypesEnum.kQueryOnlyCmdType,
                "Check press-brake tonnage & bed length against your shop machine fleet, group parts by shared V-die to minimize setups, and estimate shop hours.",
                () => SuiteIcons.CreateBrakePlannerIcon(16),
                () => SuiteIcons.CreateBrakePlannerIcon(32));

            _btnPemHoleCheck = CreateButton(defs, "PEM & ISO\nHole Check", "IPS:PemHoleCheck",
                CommandTypesEnum.kQueryOnlyCmdType,
                "Validate Sheet Metal hole diameters & bend/anvil clearances against PEM clinch nuts/studs, Rivet-Nuts, ISO Metric tap drills, and ISO clearance charts.",
                () => SuiteIcons.CreatePemHoleIcon(16),
                () => SuiteIcons.CreatePemHoleIcon(32));

            _btnPackingCg = CreateButton(defs, "Packing &\nLifting CG", "IPS:PackingCg",
                CommandTypesEnum.kQueryOnlyCmdType,
                "Calculate shipping crate dimensions, gross vs net weight, CBM volume, pallet/container fit, and lifting Center-of-Gravity balance.",
                () => SuiteIcons.CreatePackingCgIcon(16),
                () => SuiteIcons.CreatePackingCgIcon(32));

            _btnDrawingAudit = CreateButton(defs, "Drawing QC\nAuditor", "IPS:DrawingAudit",
                CommandTypesEnum.kQueryOnlyCmdType,
                "Audit active .idw or all assembly drawings for sick/detached dimensions, blank title block fields, font compliance, and missing flat-pattern bend notes.",
                () => SuiteIcons.CreateDrawingAuditIcon(16),
                () => SuiteIcons.CreateDrawingAuditIcon(32));

            _btnSwShortcuts = CreateButton(defs, "Mouse Gestures\n& Shortcuts", "IPS:SwShortcuts",
                CommandTypesEnum.kNonShapeEditCmdType,
                "Configure SolidWorks-style 4/8/12-direction Mouse Gestures (Right-Click + Drag), floating 'S'-Key Quick Bar, and custom Keyboard Shortcuts.",
                () => SuiteIcons.CreateMouseGestureIcon(16),
                () => SuiteIcons.CreateMouseGestureIcon(32));

            // Wire Events
            _btnExportFlatDxf.OnExecute += OnExportSinglePartDxf;
            _btnBatchExportDxf.OnExecute += OnBatchExportAssemblyDxf;
            _btnLaserEtchDxf.OnExecute += OnOpenLaserEtchTool;
            _btnGroupByThickness.OnExecute += OnGroupSheetMetalByThickness;
            _btnBendSequence.OnExecute += OnSinglePartBendSequence;
            _btnBatchBendDrawings.OnExecute += OnBatchAssemblyBendDrawings;
            _btnSaveDrawingPdf.OnExecute += OnSaveActiveDrawingWithThickness;
            _btnDfmCheck.OnExecute += OnRunDfmCheck;
            _btnPemHoleCheck.OnExecute += OnRunPemHoleCheck;
            _btnDrawingAudit.OnExecute += OnRunDrawingAudit;
            _btnBulkProperties.OnExecute += OnOpenBulkProperties;
            _btnEcoDiff.OnExecute += OnOpenEcoDiff;
            _btnProductionBom.OnExecute += OnOpenProductionBom;
            _btnSheetNesting.OnExecute += OnOpenSheetNesting;
            _btnWeldmentKit.OnExecute += OnOpenWeldmentKitting;
            _btnBrakePlanner.OnExecute += OnOpenBrakePlanner;
            _btnShopTravelers.OnExecute += OnOpenShopTravelers;
            _btnPackingCg.OnExecute += OnOpenPackingCg;
            _btnReleasePack.OnExecute += OnOpenReleasePackager;
            _btnSwShortcuts.OnExecute += OnOpenSwShortcutsManager;

            _uiEvents = _inventorApp.UserInterfaceManager.UserInterfaceEvents;
            _uiEvents.OnResetRibbonInterface += OnResetRibbonInterface;

            BuildUnifiedRibbons();

            // Start SolidWorks-style 12-direction Mouse Gestures, S-Key Bar & Keyboard Shortcuts engine
            try
            {
                ShortcutProfile swProfile = ShortcutProfile.Load();
                _shortcutHookService = new MouseKeyboardHookService(_inventorApp, swProfile);
                _shortcutHookService.Start();
            }
            catch (Exception hookEx)
            {
                SuiteLogger.Warn($"Mouse Gestures / Shortcut hook could not start: {hookEx.Message}");
            }

            SuiteLogger.Info("Design & Production Suite activated successfully.");
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Failed to activate Design & Production Suite.", ex);
            MessageBox.Show($"Design & Production Suite failed to activate:\n{ex.Message}", "Design & Production Suite", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    public void Deactivate()
    {
        try
        {
            ReleaseButton(ref _btnExportFlatDxf, OnExportSinglePartDxf);
            ReleaseButton(ref _btnBatchExportDxf, OnBatchExportAssemblyDxf);
            ReleaseButton(ref _btnLaserEtchDxf, OnOpenLaserEtchTool);
            ReleaseButton(ref _btnGroupByThickness, OnGroupSheetMetalByThickness);
            ReleaseButton(ref _btnBendSequence, OnSinglePartBendSequence);
            ReleaseButton(ref _btnBatchBendDrawings, OnBatchAssemblyBendDrawings);
            ReleaseButton(ref _btnSaveDrawingPdf, OnSaveActiveDrawingWithThickness);
            ReleaseButton(ref _btnDfmCheck, OnRunDfmCheck);
            ReleaseButton(ref _btnPemHoleCheck, OnRunPemHoleCheck);
            ReleaseButton(ref _btnDrawingAudit, OnRunDrawingAudit);
            ReleaseButton(ref _btnBulkProperties, OnOpenBulkProperties);
            ReleaseButton(ref _btnEcoDiff, OnOpenEcoDiff);
            ReleaseButton(ref _btnProductionBom, OnOpenProductionBom);
            ReleaseButton(ref _btnSheetNesting, OnOpenSheetNesting);
            ReleaseButton(ref _btnWeldmentKit, OnOpenWeldmentKitting);
            ReleaseButton(ref _btnBrakePlanner, OnOpenBrakePlanner);
            ReleaseButton(ref _btnShopTravelers, OnOpenShopTravelers);
            ReleaseButton(ref _btnPackingCg, OnOpenPackingCg);
            ReleaseButton(ref _btnReleasePack, OnOpenReleasePackager);
            ReleaseButton(ref _btnSwShortcuts, OnOpenSwShortcutsManager);

            if (_shortcutHookService is not null)
            {
                _shortcutHookService.Dispose();
                _shortcutHookService = null;
            }

            if (_uiEvents is not null)
            {
                _uiEvents.OnResetRibbonInterface -= OnResetRibbonInterface;
                Marshal.ReleaseComObject(_uiEvents);
                _uiEvents = null;
            }

            if (_inventorApp is not null)
            {
                Marshal.ReleaseComObject(_inventorApp);
                _inventorApp = null;
            }

            SuiteLogger.Info("Design & Production Suite deactivated.");
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Error during Deactivate.", ex);
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    public void ExecuteCommand(int commandID) { }
    public object? Automation => null;

    private static ButtonDefinition CreateButton(
        ControlDefinitions defs,
        string displayName,
        string internalName,
        CommandTypesEnum cmdType,
        string description,
        Func<System.Drawing.Bitmap> smallIconFactory,
        Func<System.Drawing.Bitmap> largeIconFactory)
    {
        object? smallIcon = SuiteIcons.TryToIPictureDisp(smallIconFactory);
        object? largeIcon = SuiteIcons.TryToIPictureDisp(largeIconFactory);

        return defs.AddButtonDefinition(
            displayName,
            internalName,
            cmdType,
            ClientId,
            description,
            displayName.Replace('\n', ' '),
            smallIcon ?? Type.Missing,
            largeIcon ?? Type.Missing,
            ButtonDisplayEnum.kAlwaysDisplayText);
    }

    private static void ReleaseButton(ref ButtonDefinition? btn, ButtonDefinitionSink_OnExecuteEventHandler handler)
    {
        if (btn is null) return;
        btn.OnExecute -= handler;
        Marshal.ReleaseComObject(btn);
        btn = null;
    }

    private void OnResetRibbonInterface(NameValueMap context)
    {
        try { BuildUnifiedRibbons(); }
        catch (Exception ex) { SuiteLogger.Error("Failed to rebuild ribbon on reset.", ex); }
    }

    /// <summary>
    /// Creates ONE unified "Design &amp; Production" Ribbon Tab across Part, Assembly, and Drawing environments.
    /// </summary>
    private void BuildUnifiedRibbons()
    {
        if (_inventorApp is null) return;
        UserInterfaceManager uiMgr = _inventorApp.UserInterfaceManager;

        // --- PART RIBBON ---
        Ribbon? partRibbon = TryGetRibbon(uiMgr, "Part");
        if (partRibbon is not null)
        {
            RibbonTab tab = GetOrCreateTab(partRibbon, "Design & Production", "IPS:Tab:Part");
            AddToPanel(tab, "Sheet Metal & Laser", "IPS:Part:SheetMetal", _btnExportFlatDxf, _btnLaserEtchDxf, _btnBendSequence);
            AddToPanel(tab, "Quality & DFM", "IPS:Part:Quality", _btnDfmCheck, _btnPemHoleCheck);
            AddToPanel(tab, "Engineering Data", "IPS:Part:Data", _btnBulkProperties);
            AddToPanel(tab, "BOM & Shipping", "IPS:Part:Bom", _btnProductionBom, _btnPackingCg);
            AddToPanel(tab, "Shortcuts & Gestures", "IPS:Part:Shortcuts", _btnSwShortcuts);
        }

        // --- ASSEMBLY RIBBON ---
        Ribbon? asmRibbon = TryGetRibbon(uiMgr, "Assembly");
        if (asmRibbon is not null)
        {
            RibbonTab tab = GetOrCreateTab(asmRibbon, "Design & Production", "IPS:Tab:Assembly");
            AddToPanel(tab, "Sheet Metal & Laser", "IPS:Asm:SheetMetal", _btnBatchExportDxf, _btnLaserEtchDxf, _btnBatchBendDrawings, _btnGroupByThickness);
            AddToPanel(tab, "Quality & Audits", "IPS:Asm:Quality", _btnDfmCheck, _btnPemHoleCheck, _btnDrawingAudit);
            AddToPanel(tab, "Engineering & ECO", "IPS:Asm:Data", _btnBulkProperties, _btnEcoDiff);
            AddToPanel(tab, "BOM, Nesting & Planning", "IPS:Asm:BomNest", _btnProductionBom, _btnSheetNesting, _btnWeldmentKit, _btnBrakePlanner);
            AddToPanel(tab, "Shop Floor & Release", "IPS:Asm:Release", _btnShopTravelers, _btnPackingCg, _btnReleasePack);
            AddToPanel(tab, "Shortcuts & Gestures", "IPS:Asm:Shortcuts", _btnSwShortcuts);
        }

        // --- DRAWING RIBBON ---
        Ribbon? dwgRibbon = TryGetRibbon(uiMgr, "Drawing");
        if (dwgRibbon is not null)
        {
            RibbonTab tab = GetOrCreateTab(dwgRibbon, "Design & Production", "IPS:Tab:Drawing");
            AddToPanel(tab, "Drawing QC & Output", "IPS:Dwg:Output", _btnDrawingAudit, _btnSaveDrawingPdf);
            AddToPanel(tab, "Shortcuts & Gestures", "IPS:Dwg:Shortcuts", _btnSwShortcuts);
        }
    }

    private static Ribbon? TryGetRibbon(UserInterfaceManager uiMgr, string name)
    {
        try { return uiMgr.Ribbons[name]; } catch { return null; }
    }

    private static RibbonTab GetOrCreateTab(Ribbon ribbon, string displayName, string internalName)
    {
        foreach (RibbonTab existing in ribbon.RibbonTabs)
        {
            if (string.Equals(existing.InternalName, internalName, StringComparison.OrdinalIgnoreCase))
                return existing;
        }
        return ribbon.RibbonTabs.Add(displayName, internalName, ClientId);
    }

    private static void AddToPanel(RibbonTab tab, string panelDisplayName, string panelInternalName, params ButtonDefinition?[] buttons)
    {
        RibbonPanel? panel = null;
        foreach (RibbonPanel existing in tab.RibbonPanels)
        {
            if (string.Equals(existing.InternalName, panelInternalName, StringComparison.OrdinalIgnoreCase))
            {
                panel = existing;
                break;
            }
        }
        panel ??= tab.RibbonPanels.Add(panelDisplayName, panelInternalName, ClientId);

        foreach (ButtonDefinition? btn in buttons)
        {
            if (btn is null) continue;
            bool exists = false;
            foreach (CommandControl ctrl in panel.CommandControls)
            {
                if (string.Equals(ctrl.InternalName, btn.InternalName, StringComparison.OrdinalIgnoreCase))
                {
                    exists = true;
                    break;
                }
            }
            if (!exists)
            {
                panel.CommandControls.AddButton(btn, UseLargeIcon: true);
            }
        }
    }

    private IWin32Window GetOwner() => new WindowWrapper((IntPtr)_inventorApp!.MainFrameHWND);

    // =========================================================================
    //  NEW SUITE COMMAND HANDLERS
    // =========================================================================

    private void OnRunDfmCheck(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            Document? doc = _inventorApp.ActiveDocument;
            if (doc is not PartDocument && doc is not AssemblyDocument)
            {
                MessageBox.Show(owner, "Please open a Part (.ipt) or Assembly (.iam) to run DFM & Design Check.", "DFM Checker", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            SuiteSettings settings = SuiteSettings.Load();
            using var dlg = new DfmCheckerDialog(_inventorApp, doc, settings);
            dlg.ShowDialog(owner);
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("DFM Check failed.", ex);
            MessageBox.Show(owner, $"DFM Check failed:\n\n{ex.Message}", "DFM Checker - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnOpenBulkProperties(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            Document? doc = _inventorApp.ActiveDocument;
            if (doc is not PartDocument && doc is not AssemblyDocument)
            {
                MessageBox.Show(owner, "Please open a Part (.ipt) or Assembly (.iam) to edit iProperties & Routing.", "iProperties & Routing", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<ScannedComponent> items = InventorHelper.ScanDocument(doc, includeDeepSheetMetalMetrics: true);
            if (items.Count == 0)
            {
                MessageBox.Show(owner, "No active components were found in this document.", "iProperties & Routing", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            SuiteSettings settings = SuiteSettings.Load();
            using var dlg = new PropertiesManagerDialog(doc, items, settings);
            dlg.ShowDialog(owner);
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Bulk iProperties Manager failed.", ex);
            MessageBox.Show(owner, $"Bulk iProperties Manager failed:\n\n{ex.Message}", "iProperties & Routing - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnOpenProductionBom(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            Document? doc = _inventorApp.ActiveDocument;
            if (doc is not PartDocument && doc is not AssemblyDocument)
            {
                MessageBox.Show(owner, "Please open a Part (.ipt) or Assembly (.iam) to generate a Production BOM & Cost Estimate.", "Production BOM", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<ScannedComponent> items = InventorHelper.ScanDocument(doc, includeDeepSheetMetalMetrics: true);
            if (items.Count == 0)
            {
                MessageBox.Show(owner, "No active components were found.", "Production BOM", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            SuiteSettings settings = SuiteSettings.Load();
            using var dlg = new ProductionBomDialog(doc, items, settings);
            dlg.ShowDialog(owner);
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Production BOM failed.", ex);
            MessageBox.Show(owner, $"Production BOM failed:\n\n{ex.Message}", "Production BOM - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnOpenSheetNesting(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            Document? doc = _inventorApp.ActiveDocument;
            if (doc is not PartDocument && doc is not AssemblyDocument)
            {
                MessageBox.Show(owner, "Please open an Assembly (.iam) or Sheet Metal Part (.ipt) to run 2D Sheet Nesting.", "2D Sheet Nesting", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<ScannedComponent> items = InventorHelper.ScanDocument(doc, includeDeepSheetMetalMetrics: true);
            if (!items.Any(i => i.Category == ComponentCategory.SheetMetal))
            {
                MessageBox.Show(owner, "No Sheet Metal parts were found in this document.", "2D Sheet Nesting", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            SuiteSettings settings = SuiteSettings.Load();
            using var dlg = new SheetNestingDialog(doc, items, settings);
            dlg.ShowDialog(owner);
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("2D Sheet Nesting failed.", ex);
            MessageBox.Show(owner, $"2D Sheet Nesting failed:\n\n{ex.Message}", "2D Sheet Nesting - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnOpenWeldmentKitting(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            if (_inventorApp.ActiveDocument is not AssemblyDocument asmDoc)
            {
                MessageBox.Show(owner, "Please open an Assembly (.iam) to run Weldment Cut-List & Hardware Kitting.", "Weldment & Hardware Kit", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<ScannedComponent> items = InventorHelper.ScanDocument((Document)asmDoc, includeDeepSheetMetalMetrics: false);
            SuiteSettings settings = SuiteSettings.Load();
            using var dlg = new WeldmentKittingDialog(_inventorApp, (Document)asmDoc, items, settings);
            dlg.ShowDialog(owner);
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Weldment & Hardware Kit failed.", ex);
            MessageBox.Show(owner, $"Weldment & Hardware Kit failed:\n\n{ex.Message}", "Weldment & Hardware Kit - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnOpenReleasePackager(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            if (_inventorApp.ActiveDocument is not AssemblyDocument asmDoc)
            {
                MessageBox.Show(owner, "Please open an Assembly (.iam) before launching One-Click Production Release Pack.", "Production Release Pack", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            SuiteSettings settings = SuiteSettings.Load();
            using var dlg = new ReleasePackagerDialog(_inventorApp, (Document)asmDoc, settings);
            dlg.ShowDialog(owner);
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Release Packager failed.", ex);
            MessageBox.Show(owner, $"Release Packager failed:\n\n{ex.Message}", "Production Release Pack - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnOpenLaserEtchTool(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            string defaultDir = _inventorApp.ActiveDocument is Document doc && !string.IsNullOrWhiteSpace(doc.FullFileName)
                ? (System.IO.Path.GetDirectoryName(doc.FullFileName) ?? System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments))
                : System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments);

            using var dlg = new DxfEtchMarkerDialog(SuiteSettings.Load(), defaultDir);
            dlg.ShowDialog(owner);
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Laser Etch DXF tool failed.", ex);
            MessageBox.Show(owner, $"Laser Etch DXF tool failed:\n\n{ex.Message}", "Laser Etch DXF", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnOpenEcoDiff(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            Document? doc = _inventorApp.ActiveDocument;
            if (doc is not AssemblyDocument && doc is not PartDocument)
            {
                MessageBox.Show(owner, "Please open an Assembly (.iam) or Part (.ipt) to run ECO Revision Diff.", "ECO Revision Diff", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<ScannedComponent> items = InventorHelper.ScanDocument(doc, includeDeepSheetMetalMetrics: true);
            using var dlg = new EcoComparatorDialog(doc, items, SuiteSettings.Load());
            dlg.ShowDialog(owner);
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("ECO Revision Diff failed.", ex);
            MessageBox.Show(owner, $"ECO Revision Diff failed:\n\n{ex.Message}", "ECO Revision Diff - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnOpenShopTravelers(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            Document? doc = _inventorApp.ActiveDocument;
            if (doc is not AssemblyDocument && doc is not PartDocument)
            {
                MessageBox.Show(owner, "Please open an Assembly (.iam) or Part (.ipt) to generate Shop-Floor Job Travelers.", "Shop Job Travelers", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<ScannedComponent> items = InventorHelper.ScanDocument(doc, includeDeepSheetMetalMetrics: true);
            using var dlg = new ShopTravelerDialog(doc, items, SuiteSettings.Load());
            dlg.ShowDialog(owner);
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Shop Job Travelers failed.", ex);
            MessageBox.Show(owner, $"Shop Job Travelers failed:\n\n{ex.Message}", "Shop Job Travelers - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnOpenBrakePlanner(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            Document? doc = _inventorApp.ActiveDocument;
            if (doc is not AssemblyDocument && doc is not PartDocument)
            {
                MessageBox.Show(owner, "Please open an Assembly (.iam) or Sheet Metal Part (.ipt) to run Press-Brake Capacity Planner.", "Press-Brake Planner", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<ScannedComponent> items = InventorHelper.ScanDocument(doc, includeDeepSheetMetalMetrics: true);
            using var dlg = new PressBrakePlannerDialog(doc, items, SuiteSettings.Load());
            dlg.ShowDialog(owner);
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Press-Brake Planner failed.", ex);
            MessageBox.Show(owner, $"Press-Brake Planner failed:\n\n{ex.Message}", "Press-Brake Planner - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnRunPemHoleCheck(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            Document? doc = _inventorApp.ActiveDocument;
            if (doc is not AssemblyDocument && doc is not PartDocument)
            {
                MessageBox.Show(owner, "Please open a Sheet Metal Part (.ipt) or Assembly (.iam) to run PEM & ISO Hole Check.", "PEM & ISO Hole Check", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<ScannedComponent> items = InventorHelper.ScanDocument(doc, includeDeepSheetMetalMetrics: true);
            PemHoleReport report = PemHoleValidatorEngine.AnalyzeComponents(InventorHelper.GetCleanDocumentName(doc), items);
            using var dlg = new PemHoleValidatorDialog(report);
            dlg.ShowDialog(owner);
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("PEM & ISO Hole Check failed.", ex);
            MessageBox.Show(owner, $"PEM & ISO Hole Check failed:\n\n{ex.Message}", "PEM & ISO Hole Check - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnOpenPackingCg(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            Document? doc = _inventorApp.ActiveDocument;
            if (doc is not AssemblyDocument && doc is not PartDocument)
            {
                MessageBox.Show(owner, "Please open an Assembly (.iam) or Part (.ipt) to compute Packing, Crating & Lifting CG.", "Packing & Lifting CG", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using var dlg = new PackingCgDialog(doc, SuiteSettings.Load());
            dlg.ShowDialog(owner);
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Packing & Lifting CG failed.", ex);
            MessageBox.Show(owner, $"Packing & Lifting CG failed:\n\n{ex.Message}", "Packing & Lifting CG - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnRunDrawingAudit(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            SuiteSettings settings = SuiteSettings.Load();
            DrawingAuditReport report;
            if (_inventorApp.ActiveDocument is DrawingDocument dwgDoc)
            {
                report = DrawingAuditorEngine.AuditActiveDrawing(dwgDoc, settings);
            }
            else if (_inventorApp.ActiveDocument is AssemblyDocument asmDoc)
            {
                report = DrawingAuditorEngine.AuditAssemblyDrawings(_inventorApp, asmDoc, settings);
            }
            else
            {
                MessageBox.Show(owner, "Please open a Drawing (.idw/.dwg) or an Assembly (.iam) to run Drawing Quality Auditor.", "Drawing QC Auditor", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using var dlg = new DrawingAuditorDialog(report);
            dlg.ShowDialog(owner);
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Drawing QC Auditor failed.", ex);
            MessageBox.Show(owner, $"Drawing QC Auditor failed:\n\n{ex.Message}", "Drawing QC Auditor - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnOpenSwShortcutsManager(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            if (_shortcutHookService is not null) _shortcutHookService.IsCustomizerOpen = true;
            try
            {
                ShortcutProfile current = _shortcutHookService?.Profile ?? ShortcutProfile.Load();
                using var dlg = new ShortcutsManagerDialog(_inventorApp, current);
                if (dlg.ShowDialog(owner) == DialogResult.OK)
                {
                    _shortcutHookService?.UpdateProfile(dlg.UpdatedProfile);
                    MessageBox.Show(owner,
                        $"SolidWorks-style Mouse Gestures ({dlg.UpdatedProfile.DirectionCount}-Direction), '{dlg.UpdatedProfile.SBarKey}'-Key Quick Bar, and {dlg.UpdatedProfile.KeyboardShortcuts.Count} Keyboard Shortcuts are now active!",
                        "Shortcuts & Gestures Updated",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
            }
            finally
            {
                if (_shortcutHookService is not null) _shortcutHookService.IsCustomizerOpen = false;
            }
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Shortcuts & Gestures manager failed.", ex);
            MessageBox.Show(owner, $"Shortcuts & Gestures manager failed:\n\n{ex.Message}", "Mouse Gestures & Shortcuts - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // =========================================================================
    //  INTEGRATED DXF EXPORT & BEND SEQUENCE COMMAND HANDLERS
    // =========================================================================

    private void OnExportSinglePartDxf(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            if (_inventorApp.ActiveDocument is not PartDocument partDoc ||
                partDoc.ComponentDefinition is not SheetMetalComponentDefinition smDef)
            {
                MessageBox.Show(owner, "Please open a Sheet Metal part (.ipt) before exporting a flat pattern DXF.", "Export Flat DXF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string partName = FlatPatternDxfExporter.GetCleanPartName(partDoc);
            double thicknessMm = FlatPatternDxfExporter.GetThicknessMm(smDef);
            string defaultDir = FlatPatternDxfExporter.GetDefaultOutputDirectory(partDoc);

            ExportSettings settings = ExportSettings.Load();
            using var dialog = new ExportDxfDialog(
                partName, thicknessMm, defaultDir, settings,
                rawPreviewProvider: (s, flip) => FlatPatternDxfExporter.ExportRawFlatPatternForPreview(partDoc, s, flip));

            if (dialog.ShowDialog(owner) != DialogResult.OK) return;

            settings = dialog.UpdatedSettings;
            settings.Save();

            string outputPath = dialog.OutputFilePath;
            DxfExportResult exportResult = FlatPatternDxfExporter.Export(partDoc, outputPath, settings, dialog.FlipBaseFace);
            DxfProcessResult stats = exportResult.ProcessResult;

            string warnings = stats.BuildWarningsSummary();
            string warnLine = string.IsNullOrEmpty(warnings) ? "" : $"\nFabrication Warnings: {warnings}";

            MessageBox.Show(owner,
                string.Format(CultureInfo.InvariantCulture,
                    "DXF exported successfully!\n\nFile: {0}\nFlat Size: {1:0.##} x {2:0.##} mm\nThickness: {3:0.##} mm\nPierces: {4}  |  Cut Length: {5:0.#} mm\nBend Lines: {6}  |  Notches Cut: {7}{8}",
                    outputPath, stats.PartWidthMm, stats.PartHeightMm, thicknessMm, stats.PierceCount, stats.TotalCutLengthMm, stats.BendLinesFound, stats.NotchesCut, warnLine),
                "Export Flat DXF", MessageBoxButtons.OK, MessageBoxIcon.Information);

            if (settings.OpenFolderAfterExport && System.IO.File.Exists(outputPath))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{outputPath}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Single-part DXF export failed.", ex);
            MessageBox.Show(owner, $"Failed to export flat pattern DXF:\n\n{ex.Message}", "Export Flat DXF - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnBatchExportAssemblyDxf(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            if (_inventorApp.ActiveDocument is not AssemblyDocument asmDoc)
            {
                MessageBox.Show(owner, "Please open an Assembly (.iam) before running Batch Export DXF.", "Batch Export DXF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<AssemblySheetMetalItem> items = AssemblyBatchExporter.ScanAssembly(asmDoc);
            if (items.Count == 0)
            {
                MessageBox.Show(owner, "No active Sheet Metal parts were found in this assembly.", "Batch Export DXF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using var dialog = new BatchExportDialog(asmDoc, items, AssemblyBatchExporter.GetDefaultBatchOutputDirectory(asmDoc), ExportSettings.Load());
            dialog.ShowDialog(owner);
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Batch DXF export failed.", ex);
            MessageBox.Show(owner, $"Batch export failed:\n\n{ex.Message}", "Batch Export DXF - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnGroupSheetMetalByThickness(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            AssemblyDocument? asmDoc = _inventorApp.ActiveEditDocument as AssemblyDocument ?? _inventorApp.ActiveDocument as AssemblyDocument;
            if (asmDoc is null)
            {
                MessageBox.Show(owner, "Please open an Assembly (.iam) to group Sheet Metal parts by thickness.", "Group by Thickness", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            BrowserOrganizeResult result = AssemblyBrowserOrganizer.GroupSheetMetalByThickness(_inventorApp, asmDoc);
            if (result.TotalSheetMetalFound == 0)
            {
                MessageBox.Show(owner, "No top-level Sheet Metal parts were found in this assembly.", "Group by Thickness", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var lines = new List<string>
            {
                result.TotalMoved > 0
                    ? $"Organized {result.TotalMoved} Sheet Metal part(s) into {result.Groups.Count} folder(s):"
                    : "All Sheet Metal parts are already organized into thickness folders:",
                ""
            };
            foreach (BrowserFolderGroupSummary g in result.Groups)
                lines.Add($"  • {g.FolderName} ({g.TotalInGroup} part{(g.TotalInGroup == 1 ? "" : "s")})");

            MessageBox.Show(owner, string.Join("\n", lines), "Group by Thickness", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Group by thickness failed.", ex);
            MessageBox.Show(owner, $"Failed to group Sheet Metal parts:\n\n{ex.Message}", "Group by Thickness - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnSinglePartBendSequence(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            if (_inventorApp.ActiveDocument is not PartDocument partDoc ||
                partDoc.ComponentDefinition is not SheetMetalComponentDefinition)
            {
                MessageBox.Show(owner, "Please open a Sheet Metal part (.ipt) before running Bend Sequence & Drawing.", "Bend Sequence & Drawing", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            BendSequenceSettings settings = BendSequenceSettings.Load();
            PartBendAnalysis analysis = SheetMetalBendAnalyzer.AnalyzePart(partDoc);
            BendSequencePlan initialPlan = BendSequencePredictor.Predict(analysis, settings);

            string defaultDir = SheetMetalBendAnalyzer.GetDefaultOutputDirectory(partDoc);
            List<string> templates = ManufacturingDrawingGenerator.DiscoverDrawingTemplates(_inventorApp);

            using var dialog = new BendSequenceDialog(analysis, initialPlan, defaultDir, templates, settings);
            if (dialog.ShowDialog(owner) != DialogResult.OK || dialog.ChosenAction == BendDialogAction.Cancel) return;

            settings = dialog.UpdatedSettings;
            settings.Save();
            BendSequencePlan finalPlan = dialog.FinalPlan;

            if (dialog.ChosenAction == BendDialogAction.ApplyBendOrderOnly)
            {
                bool ok = SheetMetalBendAnalyzer.ApplyBendSequenceToPart(partDoc, finalPlan);
                MessageBox.Show(owner,
                    ok ? $"Bend sequence ({finalPlan.Steps.Count} bends across {finalPlan.TotalOperationSteps} steps) applied to '{analysis.PartName}'!"
                       : "Could not apply bend order to the part.",
                    "Bend Sequence Applied", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                return;
            }

            DrawingGenerationResult result = ManufacturingDrawingGenerator.Generate(_inventorApp, partDoc, finalPlan, settings, dialog.OutputDrawingPath);
            MessageBox.Show(owner,
                $"Manufacturing drawing generated!\n\nDrawing: {(string.IsNullOrEmpty(result.DrawingPath) ? "(Unsaved — Open in Inventor)" : result.DrawingPath)}\n" +
                $"Bends: {finalPlan.Steps.Count} in {finalPlan.TotalOperationSteps} step(s) | V-Die: V{finalPlan.RecommendedPrimaryVDieMm:0.#} | Max Force: {finalPlan.MaxStepTonnageMetricTons:0.#}t",
                "Bend Sequence & Barlow Drawing", MessageBoxButtons.OK, MessageBoxIcon.Information);

            if (settings.OpenOutputFolderAfterGeneration && !string.IsNullOrEmpty(result.DrawingPath) && System.IO.File.Exists(result.DrawingPath))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{result.DrawingPath}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Bend Sequence & Drawing failed.", ex);
            MessageBox.Show(owner, $"Bend Sequence & Drawing failed:\n\n{ex.Message}", "Bend Sequence - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnBatchAssemblyBendDrawings(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            if (_inventorApp.ActiveDocument is not AssemblyDocument asmDoc)
            {
                MessageBox.Show(owner, "Please open an Assembly (.iam) before running Batch Bend Drawings.", "Batch Bend Drawings", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<AssemblyBendPartItem> items = AssemblyBendBatchProcessor.ScanAssembly(asmDoc);
            if (items.Count == 0)
            {
                MessageBox.Show(owner, "No active Sheet Metal parts were found in this assembly.", "Batch Bend Drawings", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using var dialog = new AssemblyBatchDrawingDialog(
                _inventorApp,
                AssemblyBendBatchProcessor.GetCleanAssemblyName(asmDoc),
                items,
                AssemblyBendBatchProcessor.GetDefaultBatchOutputDirectory(asmDoc),
                ManufacturingDrawingGenerator.DiscoverDrawingTemplates(_inventorApp),
                BendSequenceSettings.Load());
            dialog.ShowDialog(owner);
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Batch Bend Drawings failed.", ex);
            MessageBox.Show(owner, $"Batch Bend Drawings failed:\n\n{ex.Message}", "Batch Bend Drawings - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnSaveActiveDrawingWithThickness(NameValueMap context)
    {
        if (_inventorApp is null) return;
        IWin32Window owner = GetOwner();
        try
        {
            if (_inventorApp.ActiveDocument is not DrawingDocument drawingDoc)
            {
                MessageBox.Show(owner, "Please open a Drawing (.idw) first.", "Save Drawing & PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Document dwgBaseDoc = (Document)drawingDoc;
            BendSequenceSettings settings = BendSequenceSettings.Load();
            string baseName = InventorHelper.GetCustomIProperty(dwgBaseDoc, "SuggestedBaseName", "");
            double.TryParse(InventorHelper.GetCustomIProperty(dwgBaseDoc, "SuggestedThicknessMm", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double thicknessMm);
            string initialDir = InventorHelper.GetCustomIProperty(dwgBaseDoc, "SuggestedOutputDir", "");

            if (thicknessMm <= 0 || string.IsNullOrWhiteSpace(baseName))
            {
                try
                {
                    foreach (Document refDoc in drawingDoc.AllReferencedDocuments)
                    {
                        if (refDoc is PartDocument pd && pd.ComponentDefinition is SheetMetalComponentDefinition sm)
                        {
                            if (thicknessMm <= 0) thicknessMm = SheetMetalBendAnalyzer.GetThicknessMm(sm);
                            if (string.IsNullOrWhiteSpace(baseName)) baseName = SheetMetalBendAnalyzer.GetCleanPartName(pd);
                            if (string.IsNullOrWhiteSpace(initialDir)) initialDir = SheetMetalBendAnalyzer.GetDefaultOutputDirectory(pd);
                            break;
                        }
                    }
                }
                catch { }
            }

            if (string.IsNullOrWhiteSpace(baseName)) baseName = InventorHelper.GetCleanDocumentName(dwgBaseDoc);
            if (string.IsNullOrWhiteSpace(initialDir) || !Directory.Exists(initialDir))
            {
                initialDir = !string.IsNullOrWhiteSpace(drawingDoc.FullFileName)
                    ? (System.IO.Path.GetDirectoryName(drawingDoc.FullFileName) ?? System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments))
                    : System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments);
            }

            using var dlg = new SaveDrawingDialog(baseName, thicknessMm, initialDir, settings);
            if (dlg.ShowDialog(owner) != DialogResult.OK) return;

            settings.AppendThicknessToFilename = dlg.IncludeThickness;
            settings.ThicknessPosition = dlg.ThicknessPosition;
            settings.ExportPdfAlongsideDrawing = dlg.ExportPdf;
            settings.OpenOutputFolderAfterGeneration = dlg.OpenFolderAfterSave;
            settings.Save();

            string saveIdw = dlg.FinalIdwPath;
            string? outDir = System.IO.Path.GetDirectoryName(saveIdw);
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

            drawingDoc.SaveAs(saveIdw, SaveCopyAs: false);

            string pdfInfo = "";
            if (dlg.ExportPdf)
            {
                string pdfPath = System.IO.Path.ChangeExtension(saveIdw, ".pdf");
                pdfInfo = ManufacturingDrawingGenerator.TryExportPdf(_inventorApp, drawingDoc, pdfPath, out string? pdfErr)
                    ? $"\nPDF: {pdfPath}"
                    : $"\nPDF skipped: {pdfErr}";
            }

            MessageBox.Show(owner, $"Drawing saved successfully!\n\nFile: {saveIdw}{pdfInfo}", "Save Drawing & PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
            if (dlg.OpenFolderAfterSave && System.IO.File.Exists(saveIdw))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{saveIdw}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SuiteLogger.Error("Save Drawing & PDF failed.", ex);
            MessageBox.Show(owner, $"Failed to save drawing:\n\n{ex.Message}", "Save Drawing & PDF - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private sealed class WindowWrapper : IWin32Window
    {
        public IntPtr Handle { get; }
        public WindowWrapper(IntPtr handle) => Handle = handle;
    }
}
