using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SolidWorksProductionSuite.Core
{
    /// <summary>
    /// Late-bound SOLIDWORKS COM scanner using SwCom (Type.InvokeMember / IDispatch::GetIDsOfNames)
    /// so it works cleanly across SOLIDWORKS 2020-2026 without IDispatch::GetTypeInfo() errors.
    /// </summary>
    public static class SolidWorksScanner
    {
        /// <summary>
        /// Invokes SOLIDWORKS COM IModelDoc2::GetType() via IDispatch (BindingFlags.InvokeMethod)
        /// instead of System.Object.GetType().
        /// </summary>
        public static int GetSwDocType(object swModelDoc)
        {
            if (swModelDoc == null) return SwConst.swDocNONE;
            try
            {
                object raw = SwCom.Call(swModelDoc, "GetType");
                if (raw is int i) return i;
                if (raw != null && !(raw is Type)) return Convert.ToInt32(raw);
            }
            catch { }
            return SwConst.swDocNONE;
        }

        public static List<SwComponentRecord> ScanActiveDocument(object swAppObj, SuiteSettings settings)
        {
            var result = new List<SwComponentRecord>();
            if (swAppObj == null) return result;

            object doc = SwCom.Get(swAppObj, "ActiveDoc");
            if (doc == null) return result;

            int docType = GetSwDocType(doc);
            if (docType == SwConst.swDocPART)
            {
                SwComponentRecord rec = InspectPartDoc(doc, 1, settings);
                result.Add(rec);
            }
            else if (docType == SwConst.swDocASSEMBLY)
            {
                var map = new Dictionary<string, SwComponentRecord>(StringComparer.OrdinalIgnoreCase);
                object[] comps = null;
                try { comps = SwCom.Call(doc, "GetComponents", false) as object[]; } catch { }
                if (comps != null)
                {
                    foreach (object comp in comps)
                    {
                        try
                        {
                            if (comp == null) continue;
                            int sup = Convert.ToInt32(SwCom.Call(comp, "GetSuppression2"));
                            if (sup == SwConst.swComponentSuppressed) continue;

                            object model = SwCom.Call(comp, "GetModelDoc2");
                            if (model == null) continue;
                            if (GetSwDocType(model) != SwConst.swDocPART) continue;

                            string path = Convert.ToString(SwCom.Call(model, "GetPathName")) ?? "";
                            string cfg = Convert.ToString(SwCom.Get(comp, "ReferencedConfiguration"));
                            if (string.IsNullOrWhiteSpace(cfg)) cfg = "Default";
                            string key = $"{path}|{cfg}";

                            if (map.TryGetValue(key, out SwComponentRecord existing))
                            {
                                existing.Quantity++;
                            }
                            else
                            {
                                SwComponentRecord rec = InspectPartDoc(model, 1, settings, cfg);
                                map[key] = rec;
                            }
                        }
                        catch { }
                    }
                }
                result.AddRange(map.Values.OrderBy(r => r.PartNumber, StringComparer.OrdinalIgnoreCase));
            }
            return result;
        }

        public static SwComponentRecord InspectPartDoc(object partDoc, int qty, SuiteSettings settings, string configOverride = null)
        {
            string path = "";
            try { path = Convert.ToString(SwCom.Call(partDoc, "GetPathName")) ?? ""; } catch { }
            string title = "";
            try { title = Convert.ToString(SwCom.Call(partDoc, "GetTitle")) ?? "Part"; } catch { }
            string baseName = !string.IsNullOrWhiteSpace(path)
                ? Path.GetFileNameWithoutExtension(path)
                : Path.GetFileNameWithoutExtension(title);

            string cfg = configOverride;
            if (string.IsNullOrWhiteSpace(cfg))
            {
                try
                {
                    object cfgMgr = SwCom.Get(partDoc, "ConfigurationManager");
                    object actCfg = cfgMgr != null ? SwCom.Get(cfgMgr, "ActiveConfiguration") : null;
                    cfg = actCfg != null ? Convert.ToString(SwCom.Get(actCfg, "Name")) : "Default";
                    if (string.IsNullOrWhiteSpace(cfg)) cfg = "Default";
                }
                catch { cfg = "Default"; }
            }

            var rec = new SwComponentRecord
            {
                FilePath = path,
                Configuration = cfg,
                PartNumber = ReadProp(partDoc, cfg, "PartNo", "Part Number", "PartNumber") ?? baseName,
                Description = ReadProp(partDoc, cfg, "Description", "DESCRIPTION") ?? baseName,
                Finish = ReadProp(partDoc, cfg, "Finish", "Coating", "RAL") ?? "Powder Coat",
                Revision = ReadProp(partDoc, cfg, "Revision", "REV") ?? settings.DefaultRevision,
                ProcessRoute = ReadProp(partDoc, cfg, "ProcessRoute", "Routing") ?? "",
                Quantity = Math.Max(1, qty)
            };

            // Material
            try
            {
                object[] matArgs = { cfg, "" };
                string mat = Convert.ToString(SwCom.CallRef(partDoc, "GetMaterialPropertyName2", matArgs, 1)) ?? "";
                if (!string.IsNullOrWhiteSpace(mat)) rec.Material = mat;
            }
            catch { }

            // Mass & Surface Area (SOLIDWORKS units: kg, m^2, meters)
            try
            {
                object ext = SwCom.Get(partDoc, "Extension");
                object mp = ext != null ? SwCom.Call(ext, "CreateMassProperty2") : null;
                if (mp != null)
                {
                    rec.MassKg = Convert.ToDouble(SwCom.Get(mp, "Mass"));
                    rec.SurfaceAreaSqm = Convert.ToDouble(SwCom.Get(mp, "SurfaceArea"));
                }
            }
            catch { }

            // Bounding Box (meters -> mm)
            try
            {
                double[] box = SwCom.Call(partDoc, "GetPartBox", true) as double[];
                if (box != null && box.Length >= 6)
                {
                    double dx = Math.Abs(box[3] - box[0]) * 1000.0;
                    double dy = Math.Abs(box[4] - box[1]) * 1000.0;
                    double dz = Math.Abs(box[5] - box[2]) * 1000.0;
                    double[] dims = { dx, dy, dz };
                    Array.Sort(dims);
                    rec.BoxHeightMm = dims[0];
                    rec.BoxWidthMm = dims[1];
                    rec.BoxLengthMm = dims[2];
                }
            }
            catch { }

            // Traverse feature tree for SheetMetal, FlatPattern, Bends, Holes, Weldment Cut-List
            try
            {
                object feat = SwCom.Call(partDoc, "FirstFeature");
                int bendIdx = 1;
                while (feat != null)
                {
                    string ftype = "";
                    string fname = "";
                    try { ftype = Convert.ToString(SwCom.Call(feat, "GetTypeName2")) ?? ""; } catch { }
                    try { fname = Convert.ToString(SwCom.Get(feat, "Name")) ?? ""; } catch { }

                    if (ftype.Equals("SheetMetal", StringComparison.OrdinalIgnoreCase))
                    {
                        rec.IsSheetMetal = true;
                        try
                        {
                            object smd = SwCom.Call(feat, "GetDefinition");
                            if (smd != null)
                            {
                                rec.ThicknessMm = Convert.ToDouble(SwCom.Get(smd, "Thickness")) * 1000.0;
                                try { rec.KFactor = Convert.ToDouble(SwCom.Get(smd, "KFactor")); } catch { }
                            }
                        }
                        catch { }
                    }
                    else if (ftype.Equals("FlatPattern", StringComparison.OrdinalIgnoreCase))
                    {
                        rec.IsSheetMetal = true;
                        rec.HasFlatPattern = true;
                    }
                    else if (ftype.IndexOf("Bend", StringComparison.OrdinalIgnoreCase) >= 0 &&
                             !ftype.Equals("ProcessBends", StringComparison.OrdinalIgnoreCase))
                    {
                        double ang = 90.0;
                        double rad = Math.Max(1.0, rec.ThicknessMm);
                        try
                        {
                            object bd = SwCom.Call(feat, "GetDefinition");
                            if (bd != null)
                            {
                                try { rad = Convert.ToDouble(SwCom.Get(bd, "BendRadius")) * 1000.0; } catch { }
                                try { ang = Convert.ToDouble(SwCom.Get(bd, "BendAngle")) * (180.0 / Math.PI); } catch { }
                            }
                        }
                        catch { }
                        rec.Bends.Add(new BendFeatureInfo
                        {
                            Index = bendIdx++,
                            Name = fname,
                            AngleDeg = ang > 0.1 ? ang : 90.0,
                            RadiusMm = rad > 0.05 ? rad : Math.Max(1.0, rec.ThicknessMm),
                            BendLengthMm = Math.Max(20.0, rec.BoxWidthMm > 0 ? rec.BoxWidthMm : 100.0),
                            FlangeLengthMm = Math.Max(10.0, rec.BoxHeightMm > 0 ? rec.BoxHeightMm : 25.0),
                            Direction = (bendIdx % 2 == 0) ? "UP" : "DOWN"
                        });
                    }
                    else if (ftype.IndexOf("HoleWzd", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             ftype.IndexOf("SimpleHole", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        double dia = 6.6;
                        try
                        {
                            object hd = SwCom.Call(feat, "GetDefinition");
                            if (hd != null) dia = Convert.ToDouble(SwCom.Get(hd, "Diameter")) * 1000.0;
                        }
                        catch { }
                        if (dia > 0.1)
                            rec.Holes.Add(new HoleFeatureInfo { Name = fname, DiameterMm = dia, DistanceToNearestBendMm = Math.Max(4.0, rec.ThicknessMm * 3.0) });
                    }
                    else if (ftype.Equals("CutListFolder", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            object cpm = SwCom.Get(feat, "CustomPropertyManager");
                            if (cpm != null)
                            {
                                string len = GetCpmVal(cpm, "LENGTH");
                                string desc = GetCpmVal(cpm, "DESCRIPTION");
                                string bl = GetCpmVal(cpm, "Bounding Box Length");
                                string bw = GetCpmVal(cpm, "Bounding Box Width");
                                string thk = GetCpmVal(cpm, "Sheet Metal Thickness");
                                if (double.TryParse(bl, out double blMm) && blMm > rec.FlatLengthMm) rec.FlatLengthMm = blMm;
                                if (double.TryParse(bw, out double bwMm) && bwMm > rec.FlatWidthMm) rec.FlatWidthMm = bwMm;
                                if (double.TryParse(thk, out double tMm) && tMm > 0) { rec.ThicknessMm = tMm; rec.IsSheetMetal = true; }
                                if (double.TryParse(len, out double lMm) && lMm > 0 && !rec.IsSheetMetal)
                                {
                                    rec.WeldmentLengthMm = lMm;
                                    rec.WeldmentProfile = string.IsNullOrWhiteSpace(desc) ? baseName : desc;
                                }
                            }
                        }
                        catch { }
                    }

                    feat = SwCom.Call(feat, "GetNextFeature");
                }
            }
            catch { }

            if (rec.IsSheetMetal)
            {
                if (rec.FlatLengthMm <= 0) rec.FlatLengthMm = Math.Max(rec.BoxLengthMm, rec.BoxWidthMm);
                if (rec.FlatWidthMm <= 0) rec.FlatWidthMm = Math.Min(rec.BoxLengthMm, rec.BoxWidthMm);
                if (rec.CutLengthMm <= 0) rec.CutLengthMm = 2.0 * (rec.FlatLengthMm + rec.FlatWidthMm) + rec.Holes.Sum(h => Math.PI * h.DiameterMm);
            }

            rec.Category = SuiteHelper.ClassifyPart(rec);
            if (string.IsNullOrWhiteSpace(rec.ProcessRoute))
                rec.ProcessRoute = SuiteHelper.DefaultRouteFor(rec);

            return rec;
        }

        public static string ReadProp(object doc, string cfg, params string[] names)
        {
            if (doc == null) return null;
            object ext = null;
            try { ext = SwCom.Get(doc, "Extension"); } catch { return null; }
            if (ext == null) return null;

            foreach (string scope in new[] { cfg ?? "", "" })
            {
                try
                {
                    object cpm = SwCom.GetIndexed(ext, "CustomPropertyManager", scope);
                    if (cpm == null) continue;
                    foreach (string n in names)
                    {
                        string val = GetCpmVal(cpm, n);
                        if (!string.IsNullOrWhiteSpace(val)) return val.Trim();
                    }
                }
                catch { }
            }
            return null;
        }

        public static void WriteProp(object doc, string cfg, string name, string value)
        {
            if (doc == null) return;
            try
            {
                object ext = SwCom.Get(doc, "Extension");
                object cpm = ext != null ? SwCom.GetIndexed(ext, "CustomPropertyManager", cfg ?? "") : null;
                if (cpm != null)
                {
                    SwCom.Call(cpm, "Add3", name, SwConst.swCustomInfoText, value ?? "", SwConst.swCustomPropertyDeleteAndAdd);
                }
            }
            catch { }
        }

        private static string GetCpmVal(object cpm, string propName)
        {
            try
            {
                object[] args = { propName, false, "", "", false };
                SwCom.CallRef(cpm, "Get5", args, 2, 3, 4);
                string resolved = Convert.ToString(args[3]);
                string val = Convert.ToString(args[2]);
                if (!string.IsNullOrWhiteSpace(resolved)) return resolved;
                if (!string.IsNullOrWhiteSpace(val)) return val;
            }
            catch { }
            return "";
        }
    }
}
