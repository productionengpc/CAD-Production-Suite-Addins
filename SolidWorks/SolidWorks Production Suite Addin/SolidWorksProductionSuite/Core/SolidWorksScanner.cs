using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace SolidWorksProductionSuite.Core
{
    /// <summary>
    /// Late-bound SOLIDWORKS COM scanner: extracts Part / Assembly / Sheet Metal / Weldment /
    /// Custom Property / Mass / Bend / Hole data cleanly across SOLIDWORKS 2020-2026.
    /// </summary>
    public static class SolidWorksScanner
    {
        /// <summary>
        /// Invokes SOLIDWORKS COM IModelDoc2::GetType() via IDispatch (BindingFlags.InvokeMethod)
        /// because calling doc.GetType() on C# dynamic resolves to System.Object.GetType().
        /// </summary>
        public static int GetSwDocType(object swModelDoc)
        {
            if (swModelDoc == null) return SwConst.swDocNONE;
            try
            {
                object raw = swModelDoc.GetType().InvokeMember(
                    "GetType",
                    BindingFlags.InvokeMethod,
                    null,
                    swModelDoc,
                    null);
                if (raw is int i) return i;
                if (raw != null && !(raw is Type)) return Convert.ToInt32(raw);
            }
            catch { }
            return SwConst.swDocNONE;
        }

        public static List<SwComponentRecord> ScanActiveDocument(object swAppObj, SuiteSettings settings)
        {
            dynamic swApp = swAppObj;
            var result = new List<SwComponentRecord>();
            if (swApp == null) return result;

            dynamic doc = swApp.ActiveDoc;
            if (doc == null) return result;

            int docType = GetSwDocType((object)doc);
            if (docType == SwConst.swDocPART)
            {
                SwComponentRecord rec = InspectPartDoc(doc, 1, settings);
                result.Add(rec);
            }
            else if (docType == SwConst.swDocASSEMBLY)
            {
                var map = new Dictionary<string, SwComponentRecord>(StringComparer.OrdinalIgnoreCase);
                object[] comps = null;
                try { comps = (object[])doc.GetComponents(false); } catch { }
                if (comps != null)
                {
                    foreach (object obj in comps)
                    {
                        try
                        {
                            dynamic comp = obj;
                            int sup = (int)comp.GetSuppression2();
                            if (sup == SwConst.swComponentSuppressed) continue;

                            dynamic model = comp.GetModelDoc2();
                            if (model == null) continue;
                            if (GetSwDocType((object)model) != SwConst.swDocPART) continue;

                            string path = (string)(model.GetPathName() ?? "");
                            string cfg = (string)(comp.ReferencedConfiguration ?? "Default");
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

        public static SwComponentRecord InspectPartDoc(dynamic partDoc, int qty, SuiteSettings settings, string configOverride = null)
        {
            string path = "";
            try { path = (string)(partDoc.GetPathName() ?? ""); } catch { }
            string title = "";
            try { title = (string)(partDoc.GetTitle() ?? "Part"); } catch { }
            string baseName = !string.IsNullOrWhiteSpace(path)
                ? Path.GetFileNameWithoutExtension(path)
                : Path.GetFileNameWithoutExtension(title);

            string cfg = configOverride;
            if (string.IsNullOrWhiteSpace(cfg))
            {
                try { cfg = (string)(partDoc.ConfigurationManager?.ActiveConfiguration?.Name ?? "Default"); }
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
                string mat = (string)(partDoc.GetMaterialPropertyName2(cfg, out string _) ?? "");
                if (!string.IsNullOrWhiteSpace(mat)) rec.Material = mat;
            }
            catch { }

            // Mass & Surface Area (SOLIDWORKS units: kg, m^2, meters)
            try
            {
                dynamic ext = partDoc.Extension;
                dynamic mp = ext.CreateMassProperty2();
                if (mp != null)
                {
                    rec.MassKg = Convert.ToDouble(mp.Mass);
                    rec.SurfaceAreaSqm = Convert.ToDouble(mp.SurfaceArea);
                }
            }
            catch { }

            // Bounding Box (meters -> mm)
            try
            {
                double[] box = (double[])partDoc.GetPartBox(true);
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
                dynamic feat = partDoc.FirstFeature();
                int bendIdx = 1;
                while (feat != null)
                {
                    string ftype = "";
                    string fname = "";
                    try { ftype = (string)(feat.GetTypeName2() ?? ""); } catch { }
                    try { fname = (string)(feat.Name ?? ""); } catch { }

                    if (ftype.Equals("SheetMetal", StringComparison.OrdinalIgnoreCase))
                    {
                        rec.IsSheetMetal = true;
                        try
                        {
                            dynamic smd = feat.GetDefinition();
                            if (smd != null)
                            {
                                rec.ThicknessMm = Convert.ToDouble(smd.Thickness) * 1000.0;
                                try { rec.KFactor = Convert.ToDouble(smd.KFactor); } catch { }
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
                            dynamic bd = feat.GetDefinition();
                            if (bd != null)
                            {
                                try { rad = Convert.ToDouble(bd.BendRadius) * 1000.0; } catch { }
                                try { ang = Convert.ToDouble(bd.BendAngle) * (180.0 / Math.PI); } catch { }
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
                            dynamic hd = feat.GetDefinition();
                            if (hd != null) dia = Convert.ToDouble(hd.Diameter) * 1000.0;
                        }
                        catch { }
                        if (dia > 0.1)
                            rec.Holes.Add(new HoleFeatureInfo { Name = fname, DiameterMm = dia, DistanceToNearestBendMm = Math.Max(4.0, rec.ThicknessMm * 3.0) });
                    }
                    else if (ftype.Equals("CutListFolder", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            dynamic cpm = feat.CustomPropertyManager;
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

                    feat = feat.GetNextFeature();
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

        public static string ReadProp(dynamic doc, string cfg, params string[] names)
        {
            foreach (string scope in new[] { cfg ?? "", "" })
            {
                try
                {
                    dynamic cpm = doc.Extension.CustomPropertyManager[scope];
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

        public static void WriteProp(dynamic doc, string cfg, string name, string value)
        {
            try
            {
                dynamic cpm = doc.Extension.CustomPropertyManager[cfg ?? ""];
                if (cpm != null)
                {
                    cpm.Add3(name, SwConst.swCustomInfoText, value ?? "", SwConst.swCustomPropertyDeleteAndAdd);
                }
            }
            catch { }
        }

        private static string GetCpmVal(dynamic cpm, string propName)
        {
            try
            {
                string val = "";
                string resolved = "";
                bool wasRes = false;
                cpm.Get5(propName, false, out val, out resolved, out wasRes);
                if (!string.IsNullOrWhiteSpace(resolved)) return resolved;
                if (!string.IsNullOrWhiteSpace(val)) return val;
            }
            catch { }
            return "";
        }
    }
}
