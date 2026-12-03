// Submission export (2026-11-29): one .unitypackage with Fenrir_Team + Fenrir_Robot + its home arena and every
// dependency we own (Assets/OurTeam/**). Dependencies outside Assets/OurTeam (organizer assets) are listed, not exported.
//   Unity -batchmode -quit -projectPath <p> -executeMethod OurTeamBuilder.BatchExportSubmission -exportOut <file.unitypackage> -logFile <f>
// Report: Logs/OurTeamExport_report.txt (+ <file>.files.txt next to the package)
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static partial class OurTeamBuilder {
    public static void BatchExportSubmission() {
        R.Clear();
        bool ok = true;
        try {
            string outFile = LockArg("-exportOut", Path.GetFullPath("../../Dist/Submission/Fenrir_WildCard.unitypackage"));
            Directory.CreateDirectory(Path.GetDirectoryName(outFile));
            var team = AssetDatabase.LoadAssetAtPath<Turnaj.soTeam>(OurTeamFenrirSplit.FenrirTeamPath);
            if (!team || !team.RobotPrefab || !team.ArenaPrefab) { Log("!! team / robot / arena missing"); ok = false; return; }
            string robot = AssetDatabase.GetAssetPath(team.RobotPrefab), arena = AssetDatabase.GetAssetPath(team.ArenaPrefab);
            Log($"team {OurTeamFenrirSplit.FenrirTeamPath} '{team.TeamName}': robot {robot}, arena {arena}");
            var deps = AssetDatabase.GetDependencies(new[] { OurTeamFenrirSplit.FenrirTeamPath, robot, arena }, true).Distinct().OrderBy(p => p).ToArray();
            var ours = deps.Where(p => p.StartsWith("Assets/OurTeam/")).ToArray();
            var other = deps.Except(ours).ToArray();
            var bad = ours.Where(p => p.Contains("/_EvalTemp/") || p.EndsWith(".zip") || p.Contains("/Editor/")).ToArray();
            Log($"dependencies {deps.Length}: ours {ours.Length}, outside Assets/OurTeam {other.Length}, suspicious {bad.Length}");
            foreach (var p in bad) Log("!! suspicious " + p);
            ok &= bad.Length == 0;
            foreach (var p in other) Log("  ext " + p);
            var scripts = ours.Where(p => p.EndsWith(".cs")).ToArray();
            Log("scripts exported: " + string.Join(", ", scripts));
            AssetDatabase.ExportPackage(ours, outFile, ExportPackageOptions.Default);
            ok &= File.Exists(outFile);
            File.WriteAllLines(outFile + ".files.txt", ours.Concat(new[] { "", "# referenced, not exported (organizer / packages):" }).Concat(other));
            Log($"package {outFile}: {(File.Exists(outFile) ? new FileInfo(outFile).Length : -1)} bytes");
        } catch (Exception ex) { ok = false; Log("!! crashed: " + ex); Debug.LogException(ex); }
        finally {
            Log(ok ? "EXPORT OK" : "EXPORT FAILED");
            WriteReport("OurTeamExport_report.txt", R.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }
}
