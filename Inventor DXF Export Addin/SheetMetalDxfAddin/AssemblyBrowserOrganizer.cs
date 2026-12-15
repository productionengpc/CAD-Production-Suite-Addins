using System.Globalization;
using Inventor;

namespace SheetMetalDxfAddin;

public sealed class BrowserFolderGroupSummary
{
    public string FolderName { get; init; } = "";
    public double ThicknessMm { get; init; }
    public int AddedCount { get; set; }
    public int TotalInGroup { get; set; }
}

public sealed class BrowserOrganizeResult
{
    public List<BrowserFolderGroupSummary> Groups { get; } = new();
    public int TotalSheetMetalFound { get; set; }
    public int TotalMoved { get; set; }
    public int AlreadyOrganizedCount { get; set; }
    public int SkippedPatternCount { get; set; }
    public int EmptyFoldersRemoved { get; set; }
}

/// <summary>
/// Organizes ALL Sheet Metal occurrences in the active/edited assembly into ONE
/// "&lt;thickness&gt; Bracket" folder per thickness at the assembly's Model Browser root
/// (pulling Sheet Metal parts out of any existing top-level or nested folders).
/// Wrapped in a single Inventor Transaction so Ctrl+Z cleanly undoes everything.
/// </summary>
public static class AssemblyBrowserOrganizer
{
    private const string BracketFolderSuffix = " Bracket";

    public static string BuildThicknessFolderName(double thicknessMm) =>
        $"{FlatPatternDxfExporter.FormatThicknessTag(thicknessMm)}{BracketFolderSuffix}";

    public static bool IsBracketFolderName(string name) =>
        name.EndsWith(BracketFolderSuffix, StringComparison.OrdinalIgnoreCase);

    public static BrowserOrganizeResult GroupSheetMetalByThickness(
        Inventor.Application app,
        AssemblyDocument asmDoc)
    {
        var result = new BrowserOrganizeResult();
        BrowserPane modelPane = GetModelBrowserPane(asmDoc);
        BrowserNode topNode = modelPane.TopNode;

        // Collect all non-patterned Sheet Metal occurrences in this assembly grouped by rounded thickness (mm).
        var byThickness = new SortedDictionary<double, List<(ComponentOccurrence Occ, BrowserNode Node)>>();

        foreach (ComponentOccurrence occ in asmDoc.ComponentDefinition.Occurrences)
        {
            try
            {
                if (occ.IsPatternElement)
                {
                    if (IsSheetMetalOccurrence(occ, out _))
                    {
                        result.SkippedPatternCount++;
                    }
                    continue;
                }

                if (!IsSheetMetalOccurrence(occ, out double thicknessMm) || thicknessMm <= 0)
                {
                    continue;
                }

                BrowserNode? occNode = modelPane.GetBrowserNodeFromObject(occ);
                if (occNode is null) continue;

                double key = Math.Round(thicknessMm, 3);
                if (!byThickness.TryGetValue(key, out var list))
                {
                    list = new List<(ComponentOccurrence, BrowserNode)>();
                    byThickness[key] = list;
                }
                list.Add((occ, occNode));
                result.TotalSheetMetalFound++;
            }
            catch (Exception ex)
            {
                AddinLogger.Warn($"Skipped occurrence '{occ.Name}' while grouping by thickness: {ex.Message}");
            }
        }

        if (byThickness.Count == 0)
        {
            return result;
        }

        Transaction? tx = null;
        try
        {
            tx = app.TransactionManager.StartTransaction((_Document)asmDoc, "Group Sheet Metal by Thickness");

            // 1. Index ALL existing BrowserFolders recursively (top-level AND nested at any depth)
            //    so every Sheet Metal node's full ancestor folder chain is known.
            var rootFolders = new Dictionary<string, BrowserFolder>(StringComparer.OrdinalIgnoreCase);
            var allBracketFolders = new List<BrowserFolder>();
            // Maps occurrence identity -> ancestor folders ordered innermost -> outermost.
            var nodeAncestorFolders = new Dictionary<string, List<BrowserFolder>>(StringComparer.OrdinalIgnoreCase);

            IndexFoldersRecursive(topNode, new List<BrowserFolder>(), isRootLevel: true, rootFolders, allBracketFolders, nodeAncestorFolders);

            foreach (var kvp in byThickness)
            {
                double thicknessMm = kvp.Key;
                string targetFolderName = BuildThicknessFolderName(thicknessMm);
                var items = kvp.Value;

                var groupSummary = new BrowserFolderGroupSummary
                {
                    FolderName = targetFolderName,
                    ThicknessMm = thicknessMm,
                    TotalInGroup = items.Count
                };

                bool rootTargetExists = rootFolders.TryGetValue(targetFolderName, out BrowserFolder? targetFolder);
                var nodesToInsert = new List<BrowserNode>();

                foreach (var (occ, occNode) in items)
                {
                    string id = occ.Name;
                    bool hasAncestors = nodeAncestorFolders.TryGetValue(id, out List<BrowserFolder>? ancestors) && ancestors.Count > 0;

                    // Already directly inside the ONE root "<thickness> Bracket" folder -> leave in place!
                    if (rootTargetExists &&
                        hasAncestors &&
                        ancestors!.Count == 1 &&
                        string.Equals(ancestors[0].Name, targetFolderName, StringComparison.OrdinalIgnoreCase))
                    {
                        result.AlreadyOrganizedCount++;
                        continue;
                    }

                    // Pull out of ANY existing folder(s) (top-level or nested) back to the assembly root first.
                    if (hasAncestors)
                    {
                        bool removedCleanly = true;
                        foreach (BrowserFolder ancestor in ancestors!)
                        {
                            try
                            {
                                if (FolderDirectlyContains(ancestor, id))
                                {
                                    // Refresh node handle in case previous Remove invalidated proxy
                                    BrowserNode? freshNode = modelPane.GetBrowserNodeFromObject(occ) ?? occNode;
                                    ancestor.Remove(freshNode, Type.Missing, false);
                                }
                            }
                            catch (Exception ex)
                            {
                                AddinLogger.Warn($"Could not remove '{occ.Name}' from folder '{ancestor.Name}': {ex.Message}");
                                removedCleanly = false;
                                break;
                            }
                        }

                        if (!removedCleanly)
                        {
                            continue;
                        }
                    }

                    // Re-fetch BrowserNode after removing from old folder(s) to guarantee a valid node reference.
                    BrowserNode? nodeAtRoot = modelPane.GetBrowserNodeFromObject(occ) ?? occNode;
                    nodesToInsert.Add(nodeAtRoot);
                }

                if (nodesToInsert.Count > 0)
                {
                    if (rootTargetExists && targetFolder is not null)
                    {
                        foreach (BrowserNode node in nodesToInsert)
                        {
                            targetFolder.Add(node, Type.Missing, false);
                            groupSummary.AddedCount++;
                            result.TotalMoved++;
                        }
                    }
                    else
                    {
                        ObjectCollection nodeCollection = app.TransientObjects.CreateObjectCollection();
                        foreach (BrowserNode node in nodesToInsert)
                        {
                            nodeCollection.Add(node);
                        }

                        BrowserFolder created = modelPane.AddBrowserFolder(targetFolderName, nodeCollection);
                        rootFolders[targetFolderName] = created;
                        groupSummary.AddedCount = nodesToInsert.Count;
                        result.TotalMoved += nodesToInsert.Count;
                    }
                }

                result.Groups.Add(groupSummary);
            }

            // Clean up any stale or nested "* Bracket" folders that are now empty (deepest first).
            for (int i = allBracketFolders.Count - 1; i >= 0; i--)
            {
                BrowserFolder bf = allBracketFolders[i];
                try
                {
                    if (bf.BrowserNode.BrowserNodes.Count == 0)
                    {
                        bf.Delete(false);
                        result.EmptyFoldersRemoved++;
                    }
                }
                catch
                {
                    // Ignore if already deleted or locked
                }
            }

            modelPane.Update();
            tx.End();
        }
        catch
        {
            try { tx?.Abort(); } catch { /* ignore */ }
            throw;
        }

        AddinLogger.Info(string.Format(
            CultureInfo.InvariantCulture,
            "Grouped Sheet Metal in '{0}': {1} found, {2} moved into {3} root thickness Bracket folder(s), {4} already organized.",
            asmDoc.DisplayName,
            result.TotalSheetMetalFound,
            result.TotalMoved,
            result.Groups.Count,
            result.AlreadyOrganizedCount));

        return result;
    }

    private static void IndexFoldersRecursive(
        BrowserNode parentNode,
        List<BrowserFolder> currentChainOuterToInner,
        bool isRootLevel,
        Dictionary<string, BrowserFolder> rootFolders,
        List<BrowserFolder> allBracketFolders,
        Dictionary<string, List<BrowserFolder>> nodeAncestorFolders)
    {
        List<BrowserFolder> childFolders = new();
        try
        {
            foreach (BrowserFolder f in parentNode.BrowserFolders)
            {
                childFolders.Add(f);
            }
        }
        catch
        {
            return;
        }

        foreach (BrowserFolder folder in childFolders)
        {
            if (isRootLevel)
            {
                rootFolders[folder.Name] = folder;
            }
            if (IsBracketFolderName(folder.Name))
            {
                allBracketFolders.Add(folder);
            }

            var nextChain = new List<BrowserFolder>(currentChainOuterToInner) { folder };

            // Map every direct occurrence child inside this folder to its innermost->outermost ancestor chain.
            var reversedAncestors = new List<BrowserFolder>(nextChain);
            reversedAncestors.Reverse();

            try
            {
                foreach (BrowserNode child in folder.BrowserNode.BrowserNodes)
                {
                    string id = GetBrowserNodeIdentity(child);
                    if (!string.IsNullOrEmpty(id))
                    {
                        nodeAncestorFolders[id] = new List<BrowserFolder>(reversedAncestors);
                    }
                }
            }
            catch { /* ignore */ }

            // Recurse into any nested subfolders!
            IndexFoldersRecursive(folder.BrowserNode, nextChain, isRootLevel: false, rootFolders, allBracketFolders, nodeAncestorFolders);
        }
    }

    private static bool FolderDirectlyContains(BrowserFolder folder, string occName)
    {
        try
        {
            foreach (BrowserNode child in folder.BrowserNode.BrowserNodes)
            {
                if (string.Equals(GetBrowserNodeIdentity(child), occName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch { /* ignore */ }
        return false;
    }

    private static BrowserPane GetModelBrowserPane(AssemblyDocument asmDoc)
    {
        try { return asmDoc.BrowserPanes["AmBrowserArrangement"]; } catch { }
        try { return asmDoc.BrowserPanes["Model"]; } catch { }
        return asmDoc.BrowserPanes.ActivePane;
    }

    private static bool IsSheetMetalOccurrence(ComponentOccurrence occ, out double thicknessMm)
    {
        thicknessMm = 0.0;
        try
        {
            if (occ.DefinitionDocumentType != DocumentTypeEnum.kPartDocumentObject) return false;
            if (occ.Definition is not SheetMetalComponentDefinition smDef) return false;
            thicknessMm = FlatPatternDxfExporter.GetThicknessMm(smDef);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string GetBrowserNodeIdentity(BrowserNode node)
    {
        try
        {
            if (node.NativeObject is ComponentOccurrence occ)
            {
                return occ.Name;
            }
        }
        catch { /* ignore */ }

        try
        {
            return node.BrowserNodeDefinition.Label;
        }
        catch
        {
            return node.FullPath;
        }
    }
}
