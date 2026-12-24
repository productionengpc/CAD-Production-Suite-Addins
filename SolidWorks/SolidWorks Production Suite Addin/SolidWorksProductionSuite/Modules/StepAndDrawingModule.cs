using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SolidWorksProductionSuite.Core;

namespace SolidWorksProductionSuite.Modules
{
    /// <summary>
    /// SOLIDWORKS Batch STEP Exporter (for CNC &amp; Tube/Structural parts) and
    /// Automated .SLDDRW Sheet-Metal Bend Manufacturing Drawing &amp; PDF Generator.
    /// Parity with Inventor's ManufacturingDrawingGenerator, SaveDrawingDialog, and Batch STEP export.
    /// </summary>
    public static class StepAndDrawingModule
    {
        public static int ExportBatchSteps(
            object swAppObj,
            List<SwComponentRecord> records,
            string rootDir,
            int batchQty,
            out List<string> warnings)
        {
            warnings = new List<string>();
            if (swAppObj == null || records == null) return 0;

            batchQty = Math.Max(1, batchQty);
            int exported = 0;

            var targets = records.Where(r =>
                r.Category == PartCategory.MachinedOrCnc ||
                r.Category == PartCategory.TubeOrStructural).ToList();

            foreach (var rec in targets)
            {
                if (string.IsNullOrWhiteSpace(rec.FilePath) || !File.Exists(rec.FilePath))
                {
                    warnings.Add($"{rec.PartNumber}: Part file path missing or unsaved.");
                    continue;
                }

                string sub = rec.Category == PartCategory.TubeOrStructural ? "TubeLaser" : "CNC_Machined";
                string dir = Path.Combine(rootDir, sub);
                Directory.CreateDirectory(dir);
                int q = Math.Max(1, rec.Quantity) * batchQty;
                string outStep = Path.Combine(dir, SuiteHelper.SanitizeFileName($"{rec.PartNumber}_QTY{q}_{rec.Revision}") + ".step");

                if (ExportSingleStep(swAppObj, rec.FilePath, rec.Configuration, outStep, out string err))
                    exported++;
                else
                    warnings.Add($"{rec.PartNumber}: {err}");
            }
            return exported;
        }

        public static bool ExportSingleStep(object swAppObj, string partPath, string cfg, string outStepPath, out string error)
        {
            error = null;
            try
            {
                object doc = SwCom.Call(swAppObj, "GetOpenDocumentByName", partPath);
                bool openedHere = false;
                if (doc == null)
                {
                    object[] openArgs = { partPath, SwConst.swDocPART, 1, cfg ?? "", 0, 0 };
                    doc = SwCom.CallRef(swAppObj, "OpenDoc6", openArgs, 4, 5);
                    openedHere = doc != null;
                }
                if (doc == null)
                {
                    error = "Could not open part document.";
                    return false;
                }

                object ext = SwCom.Get(doc, "Extension");
                int opts = SwConst.swSaveAsOptions_Silent | SwConst.swSaveAsOptions_Copy;
                object[] saveArgs = { outStepPath, SwConst.swSaveAsCurrentVersion, opts, null, null, 0, 0 };
                bool ok = Convert.ToBoolean(SwCom.CallRef(ext, "SaveAs3", saveArgs, 5, 6));

                if (openedHere)
                {
                    try { SwCom.Call(swAppObj, "CloseDoc", partPath); } catch { }
                }

                if (!ok || !File.Exists(outStepPath))
                {
                    error = $"SOLIDWORKS SaveAs3 STEP failed (err={saveArgs[5]}).";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static int BatchGenerateBendDrawings(
            object swAppObj,
            List<SwComponentRecord> records,
            string outDir,
            SuiteSettings settings,
            bool exportPdf,
            out List<string> warnings)
        {
            warnings = new List<string>();
            if (swAppObj == null || records == null) return 0;
            Directory.CreateDirectory(outDir);

            int created = 0;
            var smParts = records.Where(r => r.Category == PartCategory.SheetMetal).ToList();
            foreach (var rec in smParts)
            {
                if (GenerateBendDrawing(swAppObj, rec, outDir, settings, exportPdf, out string err))
                    created++;
                else
                    warnings.Add($"{rec.PartNumber}: {err}");
            }
            return created;
        }

        public static bool GenerateBendDrawing(
            object swAppObj,
            SwComponentRecord rec,
            string outDir,
            SuiteSettings settings,
            bool exportPdf,
            out string error)
        {
            error = null;
            if (swAppObj == null || string.IsNullOrWhiteSpace(rec.FilePath) || !File.Exists(rec.FilePath))
            {
                error = "Sheet-metal part must be saved on disk before generating a drawing.";
                return false;
            }

            try
            {
                string tpl = "";
                try { tpl = Convert.ToString(SwCom.Call(swAppObj, "GetUserPreferenceStringValue", SwConst.swDefaultTemplateDrawing)) ?? ""; } catch { }

                object drw = SwCom.Call(swAppObj, "NewDocument", tpl, SwConst.swDwgPaperA3size, 0.420, 0.297);
                if (drw == null)
                {
                    error = "Could not create new SOLIDWORKS Drawing (.SLDDRW). Verify default drawing template in SOLIDWORKS Options -> Default Templates.";
                    return false;
                }

                // Read sheet size (meters) to lay out Front, Isometric, and Flat-Pattern views cleanly
                double w = 0.420, h = 0.297;
                try
                {
                    object sheet = SwCom.Call(drw, "GetCurrentSheet");
                    if (sheet != null)
                    {
                        object[] szArgs = { 0.0, 0.0 };
                        SwCom.CallRef(sheet, "GetSize", szArgs, 0, 1);
                        double sw = Convert.ToDouble(szArgs[0]);
                        double sh = Convert.ToDouble(szArgs[1]);
                        if (sw > 0.1 && sh > 0.1) { w = sw; h = sh; }
                    }
                }
                catch { }

                // Place Front, Isometric, and Flat Pattern views
                try { SwCom.Call(drw, "CreateDrawViewFromModelView3", rec.FilePath, "*Front", w * 0.25, h * 0.62, 0.0); } catch { }
                try { SwCom.Call(drw, "CreateDrawViewFromModelView3", rec.FilePath, "*Isometric", w * 0.78, h * 0.74, 0.0); } catch { }
                try { SwCom.Call(drw, "CreateFlatPatternViewFromModelView3", rec.FilePath, rec.Configuration ?? "", w * 0.50, h * 0.30, 0.0, false, false); } catch { }

                // Enforce Barlow annotation font on the generated drawing
                try
                {
                    object extFont = SwCom.Get(drw, "Extension");
                    object tf = SwCom.Call(extFont, "GetUserPreferenceTextFormat", 0, 0);
                    if (tf != null)
                    {
                        SwCom.Set(tf, "TypeFaceName", "Barlow");
                        SwCom.Call(extFont, "SetUserPreferenceTextFormat", 0, 0, tf);
                    }
                }
                catch { }

                string thkTag = SuiteHelper.FormatThicknessTag(rec.ThicknessMm);
                string baseName = SuiteHelper.SanitizeFileName(
                    settings.ThicknessAsPrefix
                        ? $"{thkTag}_{rec.PartNumber}_{rec.Revision}"
                        : $"{rec.PartNumber}_{thkTag}_{rec.Revision}");

                Directory.CreateDirectory(outDir);
                string drwPath = Path.Combine(outDir, baseName + ".SLDDRW");
                object ext = SwCom.Get(drw, "Extension");

                object[] saveDrwArgs = { drwPath, SwConst.swSaveAsCurrentVersion, SwConst.swSaveAsOptions_Silent, null, null, 0, 0 };
                SwCom.CallRef(ext, "SaveAs3", saveDrwArgs, 5, 6);

                if (exportPdf)
                {
                    string pdfPath = Path.Combine(outDir, baseName + ".pdf");
                    object[] savePdfArgs = { pdfPath, SwConst.swSaveAsCurrentVersion, SwConst.swSaveAsOptions_Silent, null, null, 0, 0 };
                    SwCom.CallRef(ext, "SaveAs3", savePdfArgs, 5, 6);
                }

                try { SwCom.Call(swAppObj, "CloseDoc", drwPath); } catch { }
                return File.Exists(drwPath);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static bool SaveActiveDrawingAndPdf(object swAppObj, string outDir, bool exportPdf, out string savedInfo)
        {
            savedInfo = "";
            if (swAppObj == null) { savedInfo = "SOLIDWORKS not available."; return false; }

            object doc = SwCom.Get(swAppObj, "ActiveDoc");
            if (doc == null || SolidWorksScanner.GetSwDocType(doc) != SwConst.swDocDRAWING)
            {
                savedInfo = "Active document is not a SOLIDWORKS Drawing (.SLDDRW).";
                return false;
            }

            string path = Convert.ToString(SwCom.Call(doc, "GetPathName")) ?? "";
            string title = Convert.ToString(SwCom.Call(doc, "GetTitle")) ?? "Drawing";
            string baseName = SuiteHelper.SanitizeFileName(
                !string.IsNullOrWhiteSpace(path) ? Path.GetFileNameWithoutExtension(path) : Path.GetFileNameWithoutExtension(title));

            string thk = SolidWorksScanner.ReadProp(doc, "", "Sheet Metal Thickness", "Thickness") ?? "";
            if (double.TryParse(thk, out double tMm) && tMm > 0)
            {
                string tag = SuiteHelper.FormatThicknessTag(tMm);
                if (baseName.IndexOf(tag, StringComparison.OrdinalIgnoreCase) < 0)
                    baseName = $"{tag}_{baseName}";
            }

            Directory.CreateDirectory(outDir);
            string drwPath = Path.Combine(outDir, baseName + ".SLDDRW");
            object ext = SwCom.Get(doc, "Extension");
            object[] saveDrwArgs = { drwPath, SwConst.swSaveAsCurrentVersion, SwConst.swSaveAsOptions_Silent, null, null, 0, 0 };
            bool okDrw = Convert.ToBoolean(SwCom.CallRef(ext, "SaveAs3", saveDrwArgs, 5, 6));

            string pdfPath = Path.Combine(outDir, baseName + ".pdf");
            bool okPdf = false;
            if (exportPdf)
            {
                object[] savePdfArgs = { pdfPath, SwConst.swSaveAsCurrentVersion, SwConst.swSaveAsOptions_Silent, null, null, 0, 0 };
                okPdf = Convert.ToBoolean(SwCom.CallRef(ext, "SaveAs3", savePdfArgs, 5, 6));
            }

            savedInfo = exportPdf
                ? $"Drawing: {drwPath}\nPDF: {(okPdf ? pdfPath : "(PDF export skipped/failed)")}"
                : $"Drawing: {drwPath}";
            return okDrw || okPdf;
        }
    }
}
