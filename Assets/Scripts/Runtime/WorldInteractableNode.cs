using UnityEngine;

namespace GameProject3D.Runtime
{
    public enum StationKind { Gathering, Maintenance, Target }

    public sealed class WorldInteractableNode : MonoBehaviour
    {
        public StationKind Kind { get; private set; }

        public static WorldInteractableNode Create(Transform parent, StationKind kind, PrimitiveType shape,
            Vector3 position, Vector3 scale, Color color)
        {
            GameObject station = PrototypeWorld.Block(parent, kind.ToString(), shape, position, scale, color);
            WorldInteractableNode node = station.AddComponent<WorldInteractableNode>();
            node.Kind = kind;
            return node;
        }

        public bool InReach(Transform resident)
        {
            // Two metres covers one step plus arm reach. A small forward cone
            // keeps a target behind the resident from receiving a confirmed hit.
            Vector3 offset = transform.position - resident.position;
            offset.y = 0;
            return offset.sqrMagnitude <= 4 &&
                (Kind != StationKind.Target || Vector3.Dot(resident.forward, offset.normalized) >= 0.5f);
        }
    }
}
