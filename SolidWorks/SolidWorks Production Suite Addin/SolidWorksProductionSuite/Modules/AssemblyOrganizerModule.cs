using System;
using System.Collections.Generic;
using System.Linq;
using SolidWorksProductionSuite.Core;

namespace SolidWorksProductionSuite.Modules
{
    public sealed class SwFolderGroupSummary
    {
        public string FolderName { get; set; } = "";
        public double ThicknessMm { get; set; }
        public int ComponentCount { get; set; }
    }

    public sealed class SwOrganizeResult
    {
        public List<SwFolderGroupSummary> Groups { get; } = new List<SwFolderGroupSummary>();
        public int TotalSheetMetalFound { get; set; }
        public int TotalGrouped { get; set; }
        public string Message { get; set; } = "";
    }

    /// <summary>
    /// Organizes Sheet Metal components in the active SOLIDWORKS Assembly (.SLDASM)
    /// into FeatureManager Design Tree folders named "&lt;thickness&gt; Bracket" (e.g., "2mm Bracket").
    /// Parity with Inventor's AssemblyBrowserOrganizer and Fusion's Browser Thickness Grouping.
    /// </summary>
    public static class AssemblyOrganizerModule
    {
        public static SwOrganizeResult GroupSheetMetalByThickness(object swAppObj, SuiteSettings settings)
        {
            var res = new SwOrganizeResult();
            if (swAppObj == null)
            {
                res.Message = "SOLIDWORKS application instance is unavailable.";
                return res;
            }

            object doc = SwCom.Get(swAppObj, "ActiveDoc");
            if (doc == null || SolidWorksScanner.GetSwDocType(doc) != SwConst.swDocASSEMBLY)
            {
                res.Message = "Please open a SOLIDWORKS Assembly (.SLDASM) before running Group by Thickness.";
                return res;
            }

            object[] topComps = null;
            try { topComps = SwCom.Call(doc, "GetComponents", true) as object[]; } catch { }
            if (topComps == null || topComps.Length == 0)
            {
                res.Message = "No top-level components were found in the active assembly.";
                return res;
            }

            // Group top-level non-suppressed Sheet Metal components by rounded thickness (mm)
            var byThickness = new SortedDictionary<double, List<object>>();
            var partThicknessCache = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

            foreach (object comp in topComps)
            {
                try
                {
                    if (comp == null) continue;
                    int sup = Convert.ToInt32(SwCom.Call(comp, "GetSuppression2"));
                    if (sup == SwConst.swComponentSuppressed) continue;

                    object model = SwCom.Call(comp, "GetModelDoc2");
                    if (model == null || SolidWorksScanner.GetSwDocType(model) != SwConst.swDocPART) continue;

                    string path = Convert.ToString(SwCom.Call(model, "GetPathName")) ?? "";
                    string cfg = Convert.ToString(SwCom.Get(comp, "ReferencedConfiguration")) ?? "Default";
                    string cacheKey = $"{path}|{cfg}";

                    if (!partThicknessCache.TryGetValue(cacheKey, out double thkMm))
                    {
                        SwComponentRecord rec = SolidWorksScanner.InspectPartDoc(model, 1, settings, cfg);
                        thkMm = (rec.IsSheetMetal && rec.ThicknessMm > 0) ? Math.Round(rec.ThicknessMm, 3) : 0.0;
                        partThicknessCache[cacheKey] = thkMm;
                    }

                    if (thkMm <= 0) continue;

                    if (!byThickness.TryGetValue(thkMm, out var list))
                    {
                        list = new List<object>();
                        byThickness[thkMm] = list;
                    }
                    list.Add(comp);
                    res.TotalSheetMetalFound++;
                }
                catch { }
            }

            if (byThickness.Count == 0)
            {
                res.Message = "No top-level Sheet Metal parts with valid thickness were found in this assembly.";
                return res;
            }

            object featMgr = SwCom.Get(doc, "FeatureManager");
            if (featMgr == null)
            {
                res.Message = "Could not access SOLIDWORKS FeatureManager.";
                return res;
            }

            // Collect existing feature names so we never collide on rename
            var existingNames = CollectFeatureNames(doc);

            foreach (var kv in byThickness)
            {
                double thk = kv.Key;
                List<object> compsInGroup = kv.Value;
                string baseName = SuiteHelper.BuildThicknessFolderName(thk);

                try
                {
                    SwCom.Call(doc, "ClearSelection2", true);
                    int selected = 0;
                    foreach (object comp in compsInGroup)
                    {
                        try
                        {
                            bool ok = Convert.ToBoolean(SwCom.Call(comp, "Select4", true, null, false));
                            if (ok) selected++;
                        }
                        catch { }
                    }

                    if (selected == 0) continue;

                    object folderFeat = SwCom.Call(featMgr, "InsertFeatureTreeFolder2", SwConst.swFeatureTreeFolder_Containing);
                    if (folderFeat != null)
                    {
                        string uniqueName = MakeUniqueFolderName(baseName, existingNames);
                        try
                        {
                            SwCom.Set(folderFeat, "Name", uniqueName);
                            existingNames.Add(uniqueName);
                        }
                        catch { }

                        res.Groups.Add(new SwFolderGroupSummary
                        {
                            FolderName = uniqueName,
                            ThicknessMm = thk,
                            ComponentCount = selected
                        });
                        res.TotalGrouped += selected;
                    }
                }
                catch (Exception ex)
                {
                    SuiteLogger.Warn($"GroupSheetMetalByThickness folder '{baseName}' warning: {ex.Message}");
                }
            }

            try { SwCom.Call(doc, "ClearSelection2", true); } catch { }
            res.Message = $"Grouped {res.TotalGrouped} Sheet Metal component(s) into {res.Groups.Count} thickness folder(s).";
            return res;
        }

        private static HashSet<string> CollectFeatureNames(object doc)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                object feat = SwCom.Call(doc, "FirstFeature");
                while (feat != null)
                {
                    string n = Convert.ToString(SwCom.Get(feat, "Name"));
                    if (!string.IsNullOrWhiteSpace(n)) names.Add(n);
                    feat = SwCom.Call(feat, "GetNextFeature");
                }
            }
            catch { }
            return names;
        }

        public static string MakeUniqueFolderName(string baseName, HashSet<string> existingNames)
        {
            if (existingNames == null || !existingNames.Contains(baseName)) return baseName;
            for (int i = 2; i < 100; i++)
            {
                string cand = $"{baseName} ({i})";
                if (!existingNames.Contains(cand)) return cand;
            }
            return baseName + "_" + DateTime.Now.ToString("HHmmss");
        }
    }
}
