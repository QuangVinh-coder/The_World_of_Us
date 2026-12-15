using UnityEngine;

namespace GameProject3D.Runtime
{
    public static class PrototypeWorld
    {
        public static GameObject Block(Transform parent, string name, PrimitiveType shape,
            Vector3 position, Vector3 scale, Color color)
        {
            GameObject block = GameObject.CreatePrimitive(shape);
            block.name = name;
            block.transform.SetParent(parent, false);
            block.transform.localPosition = position;
            block.transform.localScale = scale;
            // Override the URP base color locally. Editing the shared material
            // would recolor every station and could dirty a project asset.
            var properties = new MaterialPropertyBlock();
            properties.SetColor("_BaseColor", color);
            block.GetComponent<Renderer>().SetPropertyBlock(properties);
            return block;
        }

        public static WorldInteractableNode[] Build(Transform root, Transform resident)
        {
            Block(root, "Courtyard", PrimitiveType.Cube, new Vector3(0, -0.1f, 0),
                new Vector3(24, 0.2f, 24), new Color(0.39f, 0.52f, 0.51f));
            // Enclose the practice area to prevent falling off the floor and
            // provide solid obstacles for testing the camera collision offset.
            for (int side = 0; side < 4; side++)
            {
                Quaternion rotation = Quaternion.Euler(0, side * 90, 0);
                GameObject wall = Block(root, "Boundary", PrimitiveType.Cube, rotation * new Vector3(0, 1, 12),
                    new Vector3(24, 2, 0.4f), new Color(0.27f, 0.35f, 0.42f));
                wall.transform.localRotation = rotation;
            }
            GameObject body = Block(resident, "Resident", PrimitiveType.Capsule, new Vector3(0, 0.9f, 0),
                new Vector3(0.72f, 0.9f, 0.72f), new Color(0.18f, 0.32f, 0.65f));
            // The CharacterController alone owns movement collisions.
            body.GetComponent<Collider>().enabled = false;
            return new[]
            {
                WorldInteractableNode.Create(root, StationKind.Gathering, PrimitiveType.Sphere,
                    new Vector3(-1.3f, 0.5f, 1.3f), Vector3.one, new Color(0.21f, 0.82f, 0.46f)),
                WorldInteractableNode.Create(root, StationKind.Maintenance, PrimitiveType.Cube,
                    new Vector3(3, 0.5f, 2), new Vector3(1.8f, 1, 1), new Color(0.96f, 0.61f, 0.22f)),
                WorldInteractableNode.Create(root, StationKind.Target, PrimitiveType.Capsule,
                    new Vector3(0, 1, 5), Vector3.one, new Color(0.86f, 0.26f, 0.21f))
            };
        }
    }
}
