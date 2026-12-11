// Assets/Editor/BuildScript.cs
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Export du jeu en version autonome (Windows / macOS).
/// Utilisable depuis le menu Tools/Build, ou en ligne de commande :
///   Unity.exe -quit -batchmode -projectPath "..." -executeMethod BuildScript.BuildWindows
/// </summary>
public static class BuildScript
{
    const string ProductName = "LHWD";
    const string CompanyName = "Val de Travers";
    const string BundleId    = "com.valdetravers.lhwd";

    static string BuildsRoot => Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Builds");

    [MenuItem("Tools/Build/Windows (64 bits)")]
    public static void BuildWindows()
    {
        Build(BuildTarget.StandaloneWindows64, Path.Combine(BuildsRoot, "Windows", ProductName + ".exe"));
    }

    [MenuItem("Tools/Build/macOS")]
    public static void BuildMac()
    {
        Build(BuildTarget.StandaloneOSX, Path.Combine(BuildsRoot, "macOS", ProductName + ".app"));
    }

    [MenuItem("Tools/Build/Web (itch.io)")]
    public static void BuildWeb()
    {
        var webDir = Path.Combine(BuildsRoot, "Web");
        Build(BuildTarget.WebGL, webDir);

        // Zip pret a envoyer sur itch.io (index.html a la racine de l'archive).
        var zipPath = Path.Combine(BuildsRoot, ProductName + "-Web.zip");
        if (File.Exists(zipPath)) File.Delete(zipPath);
        System.IO.Compression.ZipFile.CreateFromDirectory(webDir, zipPath, System.IO.Compression.CompressionLevel.Optimal, includeBaseDirectory: false);
        Debug.Log($"[Build] Zip itch.io -> {zipPath} ({new FileInfo(zipPath).Length / (1024 * 1024)} Mo)");
        EditorUtility.RevealInFinder(zipPath);
    }

    [MenuItem("Tools/Build/Windows + macOS")]
    public static void BuildAll()
    {
        BuildWindows();
        BuildMac();
    }

    [MenuItem("Tools/Build/Windows + macOS + Web")]
    public static void BuildEverything()
    {
        BuildWindows();
        BuildMac();
        BuildWeb();
    }

    static void Build(BuildTarget target, string locationPathName)
    {
        ApplyPlayerSettings();
        if (target == BuildTarget.WebGL) ApplyWebSettings();

        var scenes = EditorBuildSettings.scenes
            .Where(s => s.enabled)
            .Select(s => s.path)
            .ToArray();

        if (scenes.Length == 0)
            throw new Exception("Aucune scene activee dans les Build Settings.");

        var dir = Path.GetDirectoryName(locationPathName);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var options = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = locationPathName,
            target = target,
            targetGroup = target == BuildTarget.WebGL ? BuildTargetGroup.WebGL : BuildTargetGroup.Standalone,
            options = BuildOptions.None
        };

        var report = BuildPipeline.BuildPlayer(options);
        var summary = report.summary;

        if (summary.result == BuildResult.Succeeded)
        {
            Debug.Log($"[Build] {target} OK -> {locationPathName} ({summary.totalSize / (1024 * 1024)} Mo, {summary.totalTime.TotalSeconds:F0} s)");
        }
        else
        {
            var message = $"[Build] {target} ECHEC ({summary.result}), {summary.totalErrors} erreur(s).";
            Debug.LogError(message);
            throw new Exception(message);
        }
    }

    /// <summary>Identite et fenetre du jeu exporte.</summary>
    static void ApplyPlayerSettings()
    {
        PlayerSettings.productName = ProductName;
        PlayerSettings.companyName = CompanyName;
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, BundleId);

        var version = VersionFromGitBranch();
        if (!string.IsNullOrEmpty(version))
        {
            PlayerSettings.bundleVersion = version;
            Debug.Log($"[Build] Version deduite de la branche git : {version}");
        }

        PlayerSettings.defaultScreenWidth = 1920;
        PlayerSettings.defaultScreenHeight = 1080;
        PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
        PlayerSettings.resizableWindow = true;
        PlayerSettings.runInBackground = true;

        AssetDatabase.SaveAssets();
    }

    /// <summary>Reglages WebGL adaptes a itch.io.</summary>
    static void ApplyWebSettings()
    {
        PlayerSettings.WebGL.template = "PROJECT:Itch";
        // Gzip + fallback : itch.io ne sert pas les en-tetes Content-Encoding, le loader decompresse lui-meme.
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
        PlayerSettings.WebGL.decompressionFallback = true;
        // Pas de cache IndexedDB : bloque parfois le chargement dans une iframe tierce (itch.io) quand
        // le navigateur cloisonne le stockage ; le cache HTTP classique suffit.
        PlayerSettings.WebGL.dataCaching = false;
        PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
        PlayerSettings.WebGL.nameFilesAsHashes = false;
        PlayerSettings.WebGL.threadsSupport = false;
        // Taille du cadre lue par itch.io (auto-detect size) ; le canvas remplit ensuite le cadre.
        PlayerSettings.defaultWebScreenWidth = 1280;
        PlayerSettings.defaultWebScreenHeight = 720;
        // La page itch.io impose la taille de l'iframe ; le canvas la remplit (voir template).
        PlayerSettings.runInBackground = true;
    }

    /// <summary>
    /// Lit le numero de version dans le nom de la branche git courante
    /// (ex. "LHWD_0.20" -> "0.20"). Retourne null si introuvable.
    /// </summary>
    static string VersionFromGitBranch()
    {
        try
        {
            var headPath = Path.Combine(Directory.GetParent(Application.dataPath).FullName, ".git", "HEAD");
            if (!File.Exists(headPath)) return null;

            var head = File.ReadAllText(headPath).Trim();   // "ref: refs/heads/LHWD_0.20"
            var m = System.Text.RegularExpressions.Regex.Match(head, @"(\d+\.\d+(?:\.\d+)?)\s*$");
            return m.Success ? m.Groups[1].Value : null;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Build] Impossible de lire la branche git : {e.Message}");
            return null;
        }
    }
}
