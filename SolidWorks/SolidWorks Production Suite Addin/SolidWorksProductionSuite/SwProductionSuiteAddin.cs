using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
using SolidWorksProductionSuite.Core;
using SolidWorksProductionSuite.Modules;

namespace SolidWorksProductionSuite
{
    /// <summary>
    /// Version-independent SOLIDWORKS 2020-2026 COM Add-In entry point (zero external interop dependencies).
    /// Registers a unified 'Design & Production' CommandManager tab (Part, Assembly, Drawing) and a
    /// Barlow-styled Task Pane housing all 14 Design & Manufacturing tools.
    /// </summary>
    [Guid("D4A9E2B7-6C1F-48A3-9E52-7F3B1A8D6405")]
    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.AutoDual)]
    public class SwProductionSuiteAddin : ISwAddin
    {
        public const string AddinGuid = "D4A9E2B7-6C1F-48A3-9E52-7F3B1A8D6405";
        private const string AddinTitle = "Design & Production Suite";
        private const string AddinDescription = "Unified SOLIDWORKS Design & Production Suite: Laser DXF + Etch Mark, Bend Setup, DFM & PEM Audit, Drawing QC, Bulk Properties, ECO Diff, Production BOM, 2D Nesting, Weldment Kit, Press-Brake Plan, Barcode Travelers, Packing CG & One-Click Release Pack.";
        private const int CmdGroupId = 17841;

        private object _swApp;
        private object _cmdMgr;
        private object _taskPaneView;
        private SwTaskPaneControl _taskPaneControl;
        private int _cookie;

        // =====================================================================
        //  64-BIT COM REGISTRATION (HKLM\SOFTWARE\SolidWorks\AddIns\{GUID})
        // =====================================================================
        [ComRegisterFunction]
        public static void RegisterFunction(Type t)
        {
            try
            {
                string guidStr = "{" + t.GUID.ToString().ToUpperInvariant() + "}";
                string keyPath = $@"SOFTWARE\SolidWorks\AddIns\{guidStr}";
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey rk = baseKey.CreateSubKey(keyPath))
                {
                    if (rk != null)
                    {
                        rk.SetValue(null, 1, RegistryValueKind.DWord); // Load at startup
                        rk.SetValue("Title", AddinTitle, RegistryValueKind.String);
                        rk.SetValue("Description", AddinDescription, RegistryValueKind.String);
                    }
                }

                // Also enable per-user startup so existing SOLIDWORKS profiles auto-load the add-in
                try
                {
                    string startupPath = $@"SOFTWARE\SolidWorks\AddInsStartup\{guidStr}";
                    using (RegistryKey hkcu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
                    using (RegistryKey sk = hkcu.CreateSubKey(startupPath))
                    {
                        sk?.SetValue(null, 1, RegistryValueKind.DWord);
                    }
                }
                catch { }
            }
            catch (Exception ex)
            {
                SuiteLogger.Error("ComRegister failed (run RegAsm as Administrator).", ex);
                throw;
            }
        }

        [ComUnregisterFunction]
        public static void UnregisterFunction(Type t)
        {
            try
            {
                string guidStr = "{" + t.GUID.ToString().ToUpperInvariant() + "}";
                string keyPath = $@"SOFTWARE\SolidWorks\AddIns\{guidStr}";
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                {
                    baseKey.DeleteSubKeyTree(keyPath, false);
                }

                try
                {
                    string startupPath = $@"SOFTWARE\SolidWorks\AddInsStartup\{guidStr}";
                    using (RegistryKey hkcu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
                    {
                        hkcu.DeleteSubKeyTree(startupPath, false);
                    }
                }
                catch { }
            }
            catch (Exception ex)
            {
                SuiteLogger.Error("ComUnregister failed.", ex);
            }
        }

        // =====================================================================
        //  ISwAddin LIFECYCLE
        // =====================================================================
        public bool ConnectToSW(object ThisSW, int Cookie)
        {
            try
            {
                _swApp = ThisSW;
                _cookie = Cookie;
                try
                {
                    SwCom.Call(_swApp, "SetAddinCallbackInfo2", 0L, this, _cookie);
                }
                catch
                {
                    SwCom.Call(_swApp, "SetAddinCallbackInfo2", 0, this, _cookie);
                }
                _cmdMgr = SwCom.Call(_swApp, "GetCommandManager", _cookie);

                try
                {
                    AddCommandManagerTab();
                }
                catch (Exception ex)
                {
                    SuiteLogger.Error("AddCommandManagerTab failed (Task Pane will still be loaded).", ex);
                }

                AddTaskPane();

                SuiteLogger.Info("SOLIDWORKS Design & Production Suite connected successfully.");
                return true;
            }
            catch (Exception ex)
            {
                SuiteLogger.Error("ConnectToSW failed.", ex);
                return false;
            }
        }

        public bool DisconnectFromSW()
        {
            try
            {
                if (_cmdMgr != null)
                {
                    try { SwCom.Call(_cmdMgr, "RemoveCommandGroup2", CmdGroupId, false); } catch { }
                    Marshal.ReleaseComObject(_cmdMgr);
                    _cmdMgr = null;
                }
                if (_taskPaneView != null)
                {
                    try { SwCom.Call(_taskPaneView, "DeleteView"); } catch { }
                    Marshal.ReleaseComObject(_taskPaneView);
                    _taskPaneView = null;
                }
                if (_taskPaneControl != null)
                {
                    try { _taskPaneControl.Dispose(); } catch { }
                    _taskPaneControl = null;
                }
                if (_swApp != null)
                {
                    Marshal.ReleaseComObject(_swApp);
                    _swApp = null;
                }
                SuiteLogger.Info("SOLIDWORKS Design & Production Suite disconnected cleanly.");
                return true;
            }
            catch (Exception ex)
            {
                SuiteLogger.Error("DisconnectFromSW error.", ex);
                return false;
            }
        }

        // =====================================================================
        //  COMMANDMANAGER TAB & BARLOW TASK PANE
        // =====================================================================
        private void AddCommandManagerTab()
        {
            if (_cmdMgr == null) return;
            string[] iconStrips = SuiteIcons.EnsureCommandManagerIconStrips();
            string[] mainIcons = SuiteIcons.EnsureMainIcons();

            object[] cgArgs = { CmdGroupId, "Design & Production", "Design & Production Engineering Suite", "", -1, true, 0 };
            object grp = SwCom.CallRef(_cmdMgr, "CreateCommandGroup2", cgArgs, 6);
            if (grp == null) return;

            try
            {
                SwCom.Set(grp, "IconList", iconStrips);
                SwCom.Set(grp, "MainIconList", mainIcons);
            }
            catch (Exception ex)
            {
                SuiteLogger.Warn("CommandGroup icon assignment warning: " + ex.Message);
            }

            var items = new[]
            {
                Tuple.Create("Export DXF + V-Notch", 0, "Interactive Sheet-Metal DXF exporter with bend-line V-notches & ETCH_MARK", "OnBatchExportDxf",   "EnableDocOpen"),
                Tuple.Create("Laser Etch Folder",    1, "Stamp a folder of existing DXFs with Part ID & UP arrow",                  "OnLaserEtchFolder",  "EnableAlways"),
                Tuple.Create("Group by Thickness",   2, "Organize Assembly Sheet Metal parts into <thickness> Bracket folders",     "OnGroupByThickness", "EnableDocOpen"),
                Tuple.Create("Bend Setup Sheets",    3, "Generate press-brake V-die & bend sequence setup sheets",                  "OnBendSetupSheets",  "EnableDocOpen"),
                Tuple.Create("Bend Drawings & PDF",  4, "Generate .SLDDRW manufacturing drawings with flat patterns & PDFs",        "OnBendDrawings",     "EnableDocOpen"),
                Tuple.Create("Save Drawing & PDF",   5, "Save active .SLDDRW with thickness naming and export PDF",                 "OnSaveDrawingPdf",   "EnableDocOpen"),
                Tuple.Create("DFM & Design Check",   6, "Audit sheet-metal holes, flanges, blanks & dup P/N",                       "OnDfmCheck",         "EnableDocOpen"),
                Tuple.Create("PEM & ISO Holes",      7, "Validate holes against PEM & ISO tap/clearance",                           "OnPemHoleCheck",     "EnableDocOpen"),
                Tuple.Create("Drawing QC Audit",     8, "Audit active .SLDDRW title block & Barlow fonts",                          "OnDrawingQcAudit",   "EnableDocOpen"),
                Tuple.Create("Bulk Properties",      9, "Edit PartNo, Finish, Revision & Process Routes",                           "OnBulkProperties",   "EnableDocOpen"),
                Tuple.Create("ECO Revision Diff",   10, "Save revision baseline or diff Rev A vs Rev B",                            "OnEcoDiff",          "EnableDocOpen"),
                Tuple.Create("Production BOM",      11, "Generate BOM, purchasing rollup & cost sheet",                             "OnProductionBom",    "EnableDocOpen"),
                Tuple.Create("2D Sheet Nesting",    12, "2D stock-sheet nesting with visual SVG layouts",                           "OnSheetNesting",     "EnableDocOpen"),
                Tuple.Create("Weldment & Kit",      13, "1D 6000mm stock bar saw nesting & hardware picklist",                      "OnWeldmentKit",      "EnableDocOpen"),
                Tuple.Create("Batch Export STEP",   14, "Batch export CNC & Tube/Structural parts to .STEP files",                  "OnBatchExportStep",  "EnableDocOpen"),
                Tuple.Create("Press-Brake Plan",    15, "Check brake tonnage/bed length & V-die batching",                          "OnBrakePlanner",     "EnableDocOpen"),
                Tuple.Create("Shop Travelers",      16, "Printable A4 Code-128 barcode job traveler cards",                         "OnShopTravelers",    "EnableDocOpen"),
                Tuple.Create("Packing & CG",        17, "Crate dimensions, CBM volume & lifting CG advisory",                       "OnPackingCg",        "EnableDocOpen"),
                Tuple.Create("Release Packager",    18, "One-click revision-stamped full release folder (+ STEPs)",                 "OnReleasePack",      "EnableDocOpen"),
                Tuple.Create("Suite Settings",      19, "Configure laser/brake rates, stock sheets, etch & V-notch defaults",       "OnSuiteSettings",    "EnableAlways")
            };

            int[] cmdIds = new int[items.Length];
            int itemType = SwConst.swMenuItem | SwConst.swToolbarItem;
            for (int i = 0; i < items.Length; i++)
            {
                var it = items[i];
                int idx = Convert.ToInt32(SwCom.Call(grp, "AddCommandItem2", it.Item1, -1, it.Item3, it.Item1, it.Item2, it.Item4, it.Item5, i + 1, itemType));
                cmdIds[i] = idx;
            }

            SwCom.Set(grp, "HasToolbar", true);
            SwCom.Set(grp, "HasMenu", true);
            SwCom.Call(grp, "Activate");

            int[] docTypes = { SwConst.swDocPART, SwConst.swDocASSEMBLY, SwConst.swDocDRAWING };
            foreach (int dt in docTypes)
            {
                try
                {
                    object tab = SwCom.Call(_cmdMgr, "GetCommandTab", dt, "Design & Production");
                    if (tab != null) SwCom.Call(_cmdMgr, "RemoveCommandTab", tab);
                    tab = SwCom.Call(_cmdMgr, "AddCommandTab", dt, "Design & Production");
                    if (tab == null) continue;

                    object box = SwCom.Call(tab, "AddCommandTabBox");
                    int[] ids = new int[items.Length];
                    int[] styles = new int[items.Length];
                    for (int i = 0; i < items.Length; i++)
                    {
                        ids[i] = Convert.ToInt32(SwCom.GetIndexed(grp, "CommandID", cmdIds[i]));
                        styles[i] = SwConst.swCommandTabButton_TextBelow | SwConst.swCommandTabButton_NoFlyout;
                    }
                    SwCom.Call(box, "AddCommands", ids, styles);
                }
                catch (Exception ex)
                {
                    SuiteLogger.Warn($"CommandTab setup warning for docType {dt}: {ex.Message}");
                }
            }
        }

        private void AddTaskPane()
        {
            try
            {
                string[] mainIcons = SuiteIcons.EnsureMainIcons();
                try
                {
                    _taskPaneView = SwCom.Call(_swApp, "CreateTaskpaneView3", mainIcons, "Design & Production Suite");
                }
                catch
                {
                    string icon = SuiteIcons.EnsureMainIcon(20);
                    _taskPaneView = SwCom.Call(_swApp, "CreateTaskpaneView2", icon, "Design & Production Suite");
                }
                if (_taskPaneView == null) return;
                _taskPaneControl = new SwTaskPaneControl(this);
                SwCom.Call(_taskPaneView, "DisplayWindowFromHandlex64", _taskPaneControl.Handle.ToInt64());
            }
            catch (Exception ex)
            {
                SuiteLogger.Warn("TaskPane creation skipped: " + ex.Message);
            }
        }

        // =====================================================================
        //  ENABLE CALLBACKS
        // =====================================================================
        public int EnableAlways() => 1;
        public int EnableDocOpen()
        {
            try { return (_swApp != null && SwCom.Get(_swApp, "ActiveDoc") != null) ? 1 : 0; }
            catch { return 0; }
        }

        private string GetActiveDocName()
        {
            try
            {
                object doc = _swApp != null ? SwCom.Get(_swApp, "ActiveDoc") : null;
                if (doc == null) return "SOLIDWORKS_Model";
                string p = Convert.ToString(SwCom.Call(doc, "GetPathName")) ?? "";
                string title = Convert.ToString(SwCom.Call(doc, "GetTitle")) ?? "Model";
                return SuiteHelper.SanitizeFileName(!string.IsNullOrWhiteSpace(p) ? Path.GetFileNameWithoutExtension(p) : title);
            }
            catch { return "SOLIDWORKS_Model"; }
        }

        // =====================================================================
        //  14 TOOL CALLBACKS (COM-VISIBLE)
        // =====================================================================
        public void OnBatchExportDxf()
        {
            RunSafe("Export Laser DXF + V-Notch", () =>
            {
                var settings = SuiteSettings.Load();
                List<SwComponentRecord> comps = SolidWorksScanner.ScanActiveDocument(_swApp, settings);
                var smParts = comps.Where(c => c.Category == PartCategory.SheetMetal).ToList();
                if (smParts.Count == 0)
                {
                    MessageBox.Show("No Sheet Metal parts were found in the active SOLIDWORKS document.", "Export Laser DXF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                using (var dlg = new DxfExportDialog(smParts, settings))
                {
                    if (dlg.ShowDialog() != DialogResult.OK || dlg.SelectedParts.Count == 0) return;
                    string folder = SwReportUi.PickFolder("Select Output Folder for Laser-Ready Sheet Metal DXFs");
                    if (folder == null) return;
                    int cnt = DxfEtchModule.BatchExportSheetMetalDxfs(_swApp, dlg.SelectedParts, folder, dlg.ResultSettings, out List<string> warns);
                    string notchDesc = dlg.ResultSettings.EnableNotches ? $"V-Notches: {dlg.ResultSettings.NotchShape}" : "V-Notches: OFF";
                    MessageBox.Show($"Exported {cnt} / {dlg.SelectedParts.Count} laser-ready DXF(s).\n{notchDesc} | Etch: {(dlg.ResultSettings.EnableAutoDxfEtch ? dlg.ResultSettings.EtchLayerName : "OFF")}\nWarnings: {warns.Count}\nFolder: {folder}", "Export Laser DXF + V-Notch");
                    SwReportUi.OpenFile(folder);
                }
            });
        }

        public void OnGroupByThickness()
        {
            RunSafe("Group Sheet Metal by Thickness", () =>
            {
                var res = AssemblyOrganizerModule.GroupSheetMetalByThickness(_swApp, SuiteSettings.Load());
                string detail = res.Groups.Count > 0
                    ? "\n\nFolders created:\n" + string.Join("\n", res.Groups.Select(g => $"  • {g.FolderName} ({g.ComponentCount} part(s))"))
                    : "";
                MessageBox.Show(res.Message + detail, "Group by Thickness", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
        }

        public void OnBendDrawings()
        {
            RunSafe("Generate Bend Drawings & PDFs", () =>
            {
                var settings = SuiteSettings.Load();
                List<SwComponentRecord> comps = SolidWorksScanner.ScanActiveDocument(_swApp, settings);
                int smCount = comps.Count(c => c.Category == PartCategory.SheetMetal);
                if (smCount == 0)
                {
                    MessageBox.Show("No Sheet Metal parts found in the active document.", "Bend Drawings & PDF");
                    return;
                }
                DialogResult pdfAns = MessageBox.Show($"Generate .SLDDRW drawings for {smCount} Sheet Metal part(s).\n\nAlso export matching .PDF files?", "Bend Drawings & PDF", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (pdfAns == DialogResult.Cancel) return;
                string folder = SwReportUi.PickFolder("Select Output Folder for .SLDDRW Drawings & PDFs");
                if (folder == null) return;
                int cnt = StepAndDrawingModule.BatchGenerateBendDrawings(_swApp, comps, folder, settings, pdfAns == DialogResult.Yes, out List<string> warns);
                MessageBox.Show($"Generated {cnt} / {smCount} SOLIDWORKS drawing(s).\nWarnings: {warns.Count}\nFolder: {folder}", "Bend Drawings & PDF");
                SwReportUi.OpenFile(folder);
            });
        }

        public void OnSaveDrawingPdf()
        {
            RunSafe("Save Drawing & PDF", () =>
            {
                string folder = SwReportUi.PickFolder("Select Output Folder to Save Active .SLDDRW & .PDF");
                if (folder == null) return;
                bool ok = StepAndDrawingModule.SaveActiveDrawingAndPdf(_swApp, folder, true, out string info);
                MessageBox.Show(info, ok ? "Save Drawing & PDF — Saved" : "Save Drawing & PDF", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                if (ok) SwReportUi.OpenFile(folder);
            });
        }

        public void OnBatchExportStep()
        {
            RunSafe("Batch Export STEP (CNC & Tubes)", () =>
            {
                var settings = SuiteSettings.Load();
                List<SwComponentRecord> comps = SolidWorksScanner.ScanActiveDocument(_swApp, settings);
                string folder = SwReportUi.PickFolder("Select Output Folder for CNC & Tube/Structural STEP Files");
                if (folder == null) return;
                int cnt = StepAndDrawingModule.ExportBatchSteps(_swApp, comps, folder, 1, out List<string> warns);
                MessageBox.Show($"Exported {cnt} STEP file(s) (CNC_Machined / TubeLaser).\nWarnings: {warns.Count}\nFolder: {folder}", "Batch Export STEP");
                SwReportUi.OpenFile(folder);
            });
        }

        public void OnSuiteSettings()
        {
            RunSafe("Suite Settings", () =>
            {
                var settings = SuiteSettings.Load();
                using (var dlg = new SuiteSettingsDialog(settings))
                {
                    if (dlg.ShowDialog() == DialogResult.OK)
                        MessageBox.Show("Production Suite settings saved.", "Suite Settings");
                }
            });
        }

        public void OnLaserEtchFolder()
        {
            RunSafe("Laser Etch DXF Folder", () =>
            {
                string folder = SwReportUi.PickFolder("Select Folder Containing Existing DXF Files to Stamp");
                if (folder == null) return;
                int cnt = DxfEtchModule.BatchStampFolder(folder, SuiteSettings.Load());
                MessageBox.Show($"Stamped {cnt} DXF file(s) with single-stroke Part ID & UP arrow.", "Laser Etch DXF");
            });
        }

        public void OnBendSetupSheets()
        {
            RunSafe("Bend Setup Sheets", () =>
            {
                var settings = SuiteSettings.Load();
                string doc = GetActiveDocName();
                List<SwComponentRecord> comps = SolidWorksScanner.ScanActiveDocument((object)_swApp, settings);
                string folder = SwReportUi.PickFolder("Select Output Folder for Bend Setup Sheets");
                if (folder == null) return;
                string html = Path.Combine(folder, $"{doc}_Bend_Setup.html");
                string xlsx = Path.Combine(folder, $"{doc}_Bend_Setup.xlsx");
                int cnt = BendSetupModule.ExportBendSetupSheets(doc, comps, html, xlsx);
                MessageBox.Show($"Generated Press-Brake Bend Setup Sheets for {cnt} bent part(s).", "Bend Setup Sheets");
                SwReportUi.OpenFile(html);
            });
        }

        public void OnDfmCheck()
        {
            RunSafe("DFM & Design Check", () =>
            {
                var settings = SuiteSettings.Load();
                string doc = GetActiveDocName();
                List<SwComponentRecord> comps = SolidWorksScanner.ScanActiveDocument((object)_swApp, settings);
                var findings = DfmPemDrawingModule.RunDfmAudit(comps, settings);
                string folder = SwReportUi.PickFolder("Select Output Folder for DFM Audit Report");
                if (folder == null) return;
                string html = Path.Combine(folder, $"{doc}_DFM_Audit.html");
                DfmPemDrawingModule.ExportAuditReport($"DFM Audit — {doc}", findings, html, Path.Combine(folder, $"{doc}_DFM_Audit.xlsx"));
                SwReportUi.OpenFile(html);
            });
        }

        public void OnPemHoleCheck()
        {
            RunSafe("PEM & ISO Hole Validator", () =>
            {
                string doc = GetActiveDocName();
                var comps = SolidWorksScanner.ScanActiveDocument(_swApp, SuiteSettings.Load());
                var findings = DfmPemDrawingModule.RunPemHoleAudit(comps);
                string folder = SwReportUi.PickFolder("Select Output Folder for PEM & ISO Hole Audit");
                if (folder == null) return;
                string html = Path.Combine(folder, $"{doc}_PEM_Audit.html");
                DfmPemDrawingModule.ExportAuditReport($"PEM & ISO Hole Audit — {doc}", findings, html, Path.Combine(folder, $"{doc}_PEM_Audit.xlsx"));
                SwReportUi.OpenFile(html);
            });
        }

        public void OnDrawingQcAudit()
        {
            RunSafe("Drawing QC Auditor", () =>
            {
                string doc = GetActiveDocName();
                var findings = DfmPemDrawingModule.RunDrawingQcAudit(_swApp);
                string folder = SwReportUi.PickFolder("Select Output Folder for Drawing QC Audit");
                if (folder == null) return;
                string html = Path.Combine(folder, $"{doc}_Drawing_QC.html");
                DfmPemDrawingModule.ExportAuditReport($"Drawing QC Audit — {doc}", findings, html, Path.Combine(folder, $"{doc}_Drawing_QC.xlsx"));
                SwReportUi.OpenFile(html);
            });
        }

        public void OnBulkProperties()
        {
            RunSafe("Bulk Custom Properties", () =>
            {
                var comps = SolidWorksScanner.ScanActiveDocument(_swApp, SuiteSettings.Load());
                using (var dlg = new BulkPropertiesDialog(comps))
                {
                    if (dlg.ShowDialog() == DialogResult.OK && dlg.ApplyRequested)
                    {
                        int n = PropertiesEcoModule.WritePropertiesBackToSolidWorks(_swApp, comps);
                        MessageBox.Show($"Updated Custom Properties on {n} open SOLIDWORKS document(s).", "Bulk Properties");
                    }
                }
            });
        }

        public void OnEcoDiff()
        {
            RunSafe("ECO Revision Diff", () =>
            {
                var settings = SuiteSettings.Load();
                string doc = GetActiveDocName();
                List<SwComponentRecord> comps = SolidWorksScanner.ScanActiveDocument((object)_swApp, settings);
                DialogResult mode = MessageBox.Show("Click YES to Compare against a Previous Baseline (.eco.json).\nClick NO to Save a New ECO Baseline Snapshot.", "ECO Revision Diff", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (mode == DialogResult.Cancel) return;
                if (mode == DialogResult.No)
                {
                    string folder = SwReportUi.PickFolder("Select Folder to Save ECO Baseline (.eco.json)");
                    if (folder == null) return;
                    string rev = SwReportUi.PromptText("ECO Baseline", "Revision Tag:", settings.DefaultRevision);
                    if (rev == null) return;
                    string p = Path.Combine(folder, $"{doc}_{SuiteHelper.SanitizeFileName(rev)}.eco.json");
                    PropertiesEcoModule.SaveSnapshot(PropertiesEcoModule.CaptureSnapshot(doc, rev, comps), p);
                    MessageBox.Show($"Saved ECO Baseline ({comps.Count} parts):\n{p}", "ECO Baseline Saved");
                    return;
                }
                using (var ofd = new OpenFileDialog { Filter = "ECO Snapshot (*.eco.json;*.json)|*.eco.json;*.json" })
                {
                    if (ofd.ShowDialog() != DialogResult.OK) return;
                    string outDir = SwReportUi.PickFolder("Select Output Folder for ECO Diff Report & Delta DXFs");
                    if (outDir == null) return;
                    var baseline = PropertiesEcoModule.LoadSnapshot(ofd.FileName);
                    var curr = PropertiesEcoModule.CaptureSnapshot(doc, settings.DefaultRevision, comps);
                    var diff = PropertiesEcoModule.CompareSnapshots(baseline, curr);
                    string html = Path.Combine(outDir, $"{doc}_ECO_Diff.html");
                    PropertiesEcoModule.ExportEcoDiffReport(baseline, curr, diff, html, Path.Combine(outDir, $"{doc}_ECO_Diff.xlsx"));
                    var changedPns = new HashSet<string>(diff.Where(d => d.Status == "Added" || d.Status == "GeometryModified").Select(d => d.PartNumber), StringComparer.OrdinalIgnoreCase);
                    int deltaDxfs = DxfEtchModule.BatchExportSheetMetalDxfs((object)_swApp, comps.Where(c => changedPns.Contains(c.PartNumber)).ToList(), Path.Combine(outDir, "Delta_Laser_DXFs"), settings, out _);
                    MessageBox.Show($"ECO Diff Complete! Delta Laser DXFs exported: {deltaDxfs}", "ECO Revision Diff");
                    SwReportUi.OpenFile(html);
                }
            });
        }

        public void OnProductionBom()
        {
            RunSafe("Production BOM & Costing", () =>
            {
                var settings = SuiteSettings.Load();
                string doc = GetActiveDocName();
                string bStr = SwReportUi.PromptText("Production BOM", "Batch Multiplier:", "1");
                if (bStr == null) return;
                int batch = int.TryParse(bStr, out int b) ? Math.Max(1, b) : 1;
                string folder = SwReportUi.PickFolder("Select Output Folder for Production BOM & Costing");
                if (folder == null) return;
                List<SwComponentRecord> comps = SolidWorksScanner.ScanActiveDocument((object)_swApp, settings);
                string html = Path.Combine(folder, $"{doc}_Cost_Sheet.html");
                var sum = BomNestingKittingModule.BuildAndExportProductionBom(doc, comps, settings, batch, Path.Combine(folder, $"{doc}_BOM.xlsx"), Path.Combine(folder, $"{doc}_BOM.csv"), html);
                MessageBox.Show($"Production BOM Ready!\nMass: {sum.TotalMassKg:0.2} kg | Est. Cost: {settings.CurrencySymbol}{sum.GrandTotalCost:N2}", "Production BOM");
                SwReportUi.OpenFile(html);
            });
        }

        public void OnSheetNesting()
        {
            RunSafe("2D Sheet Nesting", () =>
            {
                var settings = SuiteSettings.Load();
                string doc = GetActiveDocName();
                string bStr = SwReportUi.PromptText("2D Sheet Nesting", "Batch Multiplier:", "1");
                if (bStr == null) return;
                int batch = int.TryParse(bStr, out int b) ? Math.Max(1, b) : 1;
                string folder = SwReportUi.PickFolder("Select Output Folder for 2D Sheet Nesting");
                if (folder == null) return;
                List<SwComponentRecord> comps = SolidWorksScanner.ScanActiveDocument((object)_swApp, settings);
                string html = Path.Combine(folder, $"{doc}_Nesting.html");
                var res = BomNestingKittingModule.Run2DSheetNesting(doc, comps, settings, batch, Path.Combine(folder, $"{doc}_Nesting.xlsx"), html);
                MessageBox.Show($"2D Nesting Complete!\nRaw Stock Sheets: {res.TotalSheets} | Utilization: {res.OverallUtilPct:0.1}%", "2D Sheet Nesting");
                SwReportUi.OpenFile(html);
            });
        }

        public void OnWeldmentKit()
        {
            RunSafe("Weldment & Hardware Kit", () =>
            {
                var settings = SuiteSettings.Load();
                string doc = GetActiveDocName();
                string folder = SwReportUi.PickFolder("Select Output Folder for Weldment 1D Saw Nesting & Hardware Kit");
                if (folder == null) return;
                List<SwComponentRecord> comps = SolidWorksScanner.ScanActiveDocument((object)_swApp, settings);
                string html = Path.Combine(folder, $"{doc}_Weldment_Kit.html");
                var res = BomNestingKittingModule.BuildWeldmentAndHardwareKit(doc, comps, settings, 1, Path.Combine(folder, $"{doc}_Weldment_Kit.xlsx"), html);
                MessageBox.Show($"6000mm Stock Bars Needed: {res.Item1}\nHardware Pieces: {res.Item2}", "Weldment & Hardware Kit");
                SwReportUi.OpenFile(html);
            });
        }

        public void OnBrakePlanner()
        {
            RunSafe("Press-Brake Capacity Planner", () =>
            {
                string doc = GetActiveDocName();
                string folder = SwReportUi.PickFolder("Select Output Folder for Press-Brake Capacity Plan");
                if (folder == null) return;
                var comps = SolidWorksScanner.ScanActiveDocument(_swApp, SuiteSettings.Load());
                string html = Path.Combine(folder, $"{doc}_Brake_Plan.html");
                var res = BomNestingKittingModule.BuildPressBrakeCapacityPlan(doc, comps, 1, Path.Combine(folder, $"{doc}_Brake_Plan.xlsx"), html);
                MessageBox.Show($"Bent Parts: {res.Item1} | Shop Load: {res.Item2:0.2} hrs | Over-Capacity: {res.Item3}", "Press-Brake Planner");
                SwReportUi.OpenFile(html);
            });
        }

        public void OnShopTravelers()
        {
            RunSafe("Shop Job Travelers", () =>
            {
                string doc = GetActiveDocName();
                string wo = SwReportUi.PromptText("Shop Job Travelers", "Work Order Number:", "WO-001");
                if (wo == null) return;
                string folder = SwReportUi.PickFolder("Select Output Folder for Barcode Job Travelers");
                if (folder == null) return;
                var comps = SolidWorksScanner.ScanActiveDocument(_swApp, SuiteSettings.Load());
                string html = Path.Combine(folder, $"{doc}_{SuiteHelper.SanitizeFileName(wo)}_Travelers.html");
                int cnt = ShopFloorReleaseModule.ExportShopJobTravelers(doc, comps, wo, html);
                MessageBox.Show($"Generated {cnt} Printable Code-128 Barcode Job Traveler(s).", "Shop Job Travelers");
                SwReportUi.OpenFile(html);
            });
        }

        public void OnPackingCg()
        {
            RunSafe("Packing & Lifting CG", () =>
            {
                var settings = SuiteSettings.Load();
                string doc = GetActiveDocName();
                string folder = SwReportUi.PickFolder("Select Output Folder for Packing & Lifting CG Sheet");
                if (folder == null) return;
                List<SwComponentRecord> comps = SolidWorksScanner.ScanActiveDocument((object)_swApp, settings);
                string html = Path.Combine(folder, $"{doc}_Packing_CG.html");
                var res = ShopFloorReleaseModule.CalculateAndExportPackingCg(doc, comps, settings, Path.Combine(folder, $"{doc}_Packing_CG.xlsx"), html);
                MessageBox.Show($"Crate: {res.CrateLengthMm:0} x {res.CrateWidthMm:0} x {res.CrateHeightMm:0} mm ({res.CbmVolume:0.3} m³)\nGross: {res.GrossMassKg:0.1} kg", "Packing & Lifting CG");
                SwReportUi.OpenFile(html);
            });
        }

        public void OnReleasePack()
        {
            RunSafe("One-Click Release Packager", () =>
            {
                var settings = SuiteSettings.Load();
                string doc = GetActiveDocName();
                string rev = SwReportUi.PromptText("One-Click Release Pack", "Release Revision Tag:", settings.DefaultRevision);
                if (rev == null) return;
                string bStr = SwReportUi.PromptText("One-Click Release Pack", "Batch Multiplier:", "1");
                if (bStr == null) return;
                int batch = int.TryParse(bStr, out int b) ? Math.Max(1, b) : 1;
                string folder = SwReportUi.PickFolder("Select Root Folder for Complete Production Release Package");
                if (folder == null) return;
                List<SwComponentRecord> comps = SolidWorksScanner.ScanActiveDocument((object)_swApp, settings);
                var res = ShopFloorReleaseModule.RunOneClickReleasePack(_swApp, doc, comps, folder, rev, batch, settings);
                MessageBox.Show($"Release Package Complete!\nFolder: {res.ReleaseFolder}\nDXFs: {res.DxfsExported} | STEPs: {res.StepsExported} | Sheets: {res.SheetsNeeded} | Bars: {res.StockBarsNeeded} | DFM: {res.DfmErrors} Err / {res.DfmWarnings} Warn", "Release Pack Complete");
                SwReportUi.OpenFile(res.ManifestHtmlPath);
            });
        }

        private static void RunSafe(string title, Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                SuiteLogger.Error(title + " failed.", ex);
                MessageBox.Show($"{title} failed:\n\n{ex.Message}", "Design & Production Suite — Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    /// <summary>
    /// Barlow-styled SOLIDWORKS Task Pane launcher housing all 14 Design & Production tools.
    /// </summary>
    public sealed class SwTaskPaneControl : UserControl
    {
        public SwTaskPaneControl(SwProductionSuiteAddin addin)
        {
            BackColor = Color.FromArgb(248, 250, 252);
            Font = new Font("Barlow", 9.5f);
            AutoScroll = true;

            var hdr = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = Color.FromArgb(27, 54, 93), Padding = new Padding(10, 8, 10, 6) };
            hdr.Controls.Add(new Label { Text = "Design & Production Suite", ForeColor = Color.White, Font = new Font("Barlow", 11f, FontStyle.Bold), Dock = DockStyle.Top, Height = 22 });
            hdr.Controls.Add(new Label { Text = "SOLIDWORKS Manufacturing Automation", ForeColor = Color.FromArgb(203, 213, 225), Font = new Font("Barlow", 8f), Dock = DockStyle.Bottom, Height = 14 });

            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(10) };

            Action<string, Color, Action> addBtn = (label, col, fn) =>
            {
                var btn = new Button
                {
                    Text = label,
                    Width = 215,
                    Height = 32,
                    Margin = new Padding(0, 0, 0, 6),
                    BackColor = col,
                    ForeColor = Color.White,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Barlow", 9.5f, FontStyle.Bold),
                    TextAlign = ContentAlignment.MiddleLeft,
                    Padding = new Padding(8, 0, 0, 0),
                    Cursor = Cursors.Hand
                };
                btn.FlatAppearance.BorderSize = 0;
                btn.Click += (s, e) => fn();
                flow.Controls.Add(btn);
            };

            addBtn("1. Export DXF + V-Notch",      Color.FromArgb(2, 132, 199),  addin.OnBatchExportDxf);
            addBtn("2. Laser Etch DXF Folder",     Color.FromArgb(14, 165, 233), addin.OnLaserEtchFolder);
            addBtn("3. Group by Thickness",        Color.FromArgb(8, 145, 178),  addin.OnGroupByThickness);
            addBtn("4. Press-Brake Bend Setup",    Color.FromArgb(234, 88, 12),  addin.OnBendSetupSheets);
            addBtn("5. Bend Drawings & PDF",       Color.FromArgb(194, 65, 12),  addin.OnBendDrawings);
            addBtn("6. Save Drawing & PDF",        Color.FromArgb(185, 28, 28),  addin.OnSaveDrawingPdf);
            addBtn("7. DFM & Design Check",        Color.FromArgb(220, 38, 38),  addin.OnDfmCheck);
            addBtn("8. PEM & ISO Hole Validator",  Color.FromArgb(190, 24, 93),  addin.OnPemHoleCheck);
            addBtn("9. Drawing QC Auditor",        Color.FromArgb(124, 58, 237), addin.OnDrawingQcAudit);
            addBtn("10. Bulk Custom Properties",   Color.FromArgb(27, 54, 93),   addin.OnBulkProperties);
            addBtn("11. ECO Revision Diff & Delta",Color.FromArgb(217, 119, 6),  addin.OnEcoDiff);
            addBtn("12. Production BOM & Costing", Color.FromArgb(21, 128, 61),  addin.OnProductionBom);
            addBtn("13. 2D Sheet Nesting",         Color.FromArgb(13, 148, 136), addin.OnSheetNesting);
            addBtn("14. Weldment & Hardware Kit",  Color.FromArgb(79, 70, 229),  addin.OnWeldmentKit);
            addBtn("15. Batch Export STEP",        Color.FromArgb(37, 99, 235),  addin.OnBatchExportStep);
            addBtn("16. Press-Brake Capacity Plan",Color.FromArgb(180, 83, 9),   addin.OnBrakePlanner);
            addBtn("17. Shop Barcode Travelers",   Color.FromArgb(30, 41, 59),   addin.OnShopTravelers);
            addBtn("18. Packing & Lifting CG",     Color.FromArgb(101, 163, 13), addin.OnPackingCg);
            addBtn("19. One-Click Release Pack",   Color.FromArgb(15, 118, 110), addin.OnReleasePack);
            addBtn("20. Suite Settings",           Color.FromArgb(71, 85, 105),  addin.OnSuiteSettings);

            Controls.Add(flow);
            Controls.Add(hdr);
        }
    }
}
