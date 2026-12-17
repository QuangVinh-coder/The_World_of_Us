// This editor-only importer binds the two exported part sets to the actual model asset.
// Unity does not infer a group from empty FBX parents that contain skinned children.
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

internal sealed class ResidentLevelOfDetailImporter : AssetPostprocessor
{
    private const string ResidentPath = "Assets/Art/VerticalSlice/Character_VerticalSliceResident/"
        + "Character_VerticalSliceResident.fbx";

    // Plan 08 specifies one screen-height transition for the whole body. Independent
    // thresholds would make small features such as the eyes disappear before the head.
    private const float DetailedHeight = 0.25f;
    private const float DistantHeight = 0.01f;

    private static readonly string[] Parts =
    {
        "ResidentBody", "ResidentCollar", "ResidentNeck", "ResidentHair", "ResidentHands", "ResidentHead"
    };

    // Unity can initialize the hierarchy from the first equipped take. Restore only the
    // grip rotations from the skin, so all animation curves and clip identifiers survive.
    private static bool RestoreFingerRotations(SkinnedMeshRenderer hands)
    {
        var bones = hands.bones;
        var poses = hands.sharedMesh.bindposes;
        if (bones.Length != poses.Length)
            return false;

        // Two phalanges for each thumb and two shared finger hinges per hand.
        var rotations = new Dictionary<Transform, Quaternion>();
        foreach (string side in new[] { "Left", "Right" })
        {
            foreach (string prefix in new[] { "Thumb_01_", "Thumb_02_", "Fingers_Grip_01_", "Fingers_Grip_02_" })
            {
                int index = Array.FindIndex(bones, bone => bone != null && bone.name == prefix + side);
                if (index < 0)
                    return false;
                int parent = Array.IndexOf(bones, bones[index].parent);
                if (parent < 0)
                    return false;
                // Each bind matrix maps mesh coordinates to joint space. Applying the
                // parent matrix after the inverse child gives its local rest rotation.
                var local = poses[parent] * poses[index].inverse;
                rotations.Add(bones[index], local.rotation.normalized);
            }
        }
        foreach (var pair in rotations)
            pair.Key.localRotation = pair.Value;
        return true;
    }

    private void OnPostprocessModel(GameObject root)
    {
        if (!string.Equals(assetPath, ResidentPath, StringComparison.Ordinal))
            return;

        var renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        var groups = root.GetComponentsInChildren<LODGroup>(true);
        if (renderers.Length != Parts.Length * 2 || groups.Length > 1 ||
            (groups.Length == 1 && groups[0].gameObject != root))
        {
            context.LogImportError("The resident needs exactly two sets of six skinned parts and one root group.");
            return;
        }

        var byName = new Dictionary<string, SkinnedMeshRenderer>(StringComparer.Ordinal);
        foreach (var renderer in renderers)
        {
            if (renderer.sharedMesh == null || byName.ContainsKey(renderer.name))
            {
                context.LogImportError("Missing mesh or duplicate resident part " + renderer.name);
                return;
            }
            byName.Add(renderer.name, renderer);
        }

        var detail = new Renderer[Parts.Length];
        var distance = new Renderer[Parts.Length];
        for (int index = 0; index < Parts.Length; index++)
        {
            if (!byName.TryGetValue(Parts[index] + "_Detail", out var nearPart) ||
                !byName.TryGetValue(Parts[index] + "_Distance", out var farPart))
            {
                context.LogImportError("Both resident levels must include " + Parts[index]);
                return;
            }
            detail[index] = nearPart;
            distance[index] = farPart;
        }

        if (!RestoreFingerRotations(byName["ResidentHands_Detail"]))
        {
            context.LogImportError("The resident needs all eight grip joints and their parent bind poses.");
            return;
        }

        // Validate the full set first. An incomplete group can orphan a renderer that
        // remains visible even when its matching level has already been culled.
        var group = groups.Length == 0 ? root.AddComponent<LODGroup>() : groups[0];
        group.SetLODs(new[] { new LOD(DetailedHeight, detail), new LOD(DistantHeight, distance) });
        // Skinned renderer bounds include the extreme poses in all clips. Measure the
        // standing mesh instead, so a long reach does not change the switch distance.
        // Individual renderer bounds retain their full animation range for visibility.
        var standing = new Bounds();
        bool hasVertex = false;
        var baked = new Mesh();
        try
        {
            foreach (var renderer in renderers)
            {
                renderer.BakeMesh(baked);
                var toRoot = root.transform.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                foreach (var vertex in baked.vertices)
                {
                    var point = toRoot.MultiplyPoint3x4(vertex);
                    if (!hasVertex)
                        standing = new Bounds(point, Vector3.zero);
                    else
                        standing.Encapsulate(point);
                    hasVertex = true;
                }
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(baked);
        }
        if (!hasVertex || standing.size.y <= 0)
        {
            context.LogImportError("Cannot measure the standing resident.");
            return;
        }
        group.localReferencePoint = standing.center;
        group.size = standing.size.y;
    }
}
