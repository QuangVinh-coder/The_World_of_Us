#if UNITY_EDITOR && GAMEPROJECT3D_FISHNET
using System;
using FishNet.Configuring;
using UnityEditor;

namespace GameProject3D.Networking
{
    // FishNet's default prefab generator writes DefaultPrefabObjects.asset directly
    // into Assets/ unless PrefabGeneratorConfigurations.DefaultPrefabObjectsPath is
    // redirected before Generator.GetDefaultPrefabObjects executes. Keeping the asset
    // inside Assets/Scripts/Networking/FishNet/ prevents uncontrolled Assets/ root
    // mutations during Editor sessions and headless test runs.
    [InitializeOnLoad]
    internal sealed class FishNetPrefabCollectionLocationBootstrap : AssetPostprocessor
    {
        private const string RelocatedDefaultPrefabObjectsPath =
            "Assets/Scripts/Networking/FishNet/DefaultPrefabObjects.asset";

        static FishNetPrefabCollectionLocationBootstrap()
        {
            ApplyRelocatedDefaultPrefabObjectsPath();
        }

        // Run before FishNet's Generator postprocessor (which uses default order 0)
        // so the redirected path is active even during cold-cache asset imports.
        public override int GetPostprocessOrder() => int.MinValue;

        private static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            ApplyRelocatedDefaultPrefabObjectsPath();
        }

        private static void ApplyRelocatedDefaultPrefabObjectsPath()
        {
            PrefabGeneratorConfigurations prefabGeneratorSettings = Configuration.Configurations.PrefabGenerator;
            if (!string.Equals(
                    prefabGeneratorSettings.DefaultPrefabObjectsPath,
                    RelocatedDefaultPrefabObjectsPath,
                    StringComparison.Ordinal))
            {
                prefabGeneratorSettings.DefaultPrefabObjectsPath = RelocatedDefaultPrefabObjectsPath;
            }
        }
    }
}
#endif
