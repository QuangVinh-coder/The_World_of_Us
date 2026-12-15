using GameProject3D.Domain;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace GameProject3D.Runtime
{
    public sealed class PrototypeSandbox : MonoBehaviour
    {
        [SerializeField] private InputActionAsset inputTemplate = null;
        public CombatActionStateMachine Combat { get; } = new CombatActionStateMachine();
        public ResidentInventoryState Inventory { get; } = new ResidentInventoryState();
        public CharacterController Resident { get; private set; }
        public PrototypeHud Interface { get; private set; }
        public Camera View { get; private set; }
        public WorldInteractableNode[] Stations { get; private set; }
        private InputActionAsset localActions;
        private InputActionMap controls;
        private GeneralizedActivityService activities;
        private ShoulderMovement movement;

        private void Awake()
        {
            // Clone the shared asset to keep enable state and any future
            // overrides from leaking into another scene or the template.
            localActions = Instantiate(inputTemplate);
            controls = localActions.FindActionMap("Player", true);
            activities = new GeneralizedActivityService(Inventory, Combat);
            Resident = new GameObject("Resident").AddComponent<CharacterController>();
            Resident.transform.SetParent(transform, false);
            Resident.radius = 0.36f;
            Resident.height = 1.8f;
            Resident.center = Vector3.up * 0.9f;
            Stations = PrototypeWorld.Build(transform, Resident.transform);
            View = new GameObject("Shoulder camera").AddComponent<Camera>();
            View.transform.SetParent(transform, false);
            View.tag = "MainCamera";
            View.nearClipPlane = 0.06f;
            View.clearFlags = CameraClearFlags.SolidColor;
            View.backgroundColor = new Color(0.56f, 0.77f, 0.91f);
            movement = new ShoulderMovement(Resident, View.transform, controls);
            Interface = gameObject.AddComponent<PrototypeHud>();
            Interface.Initialize(View);
            Combat.PhaseChanged += OnPhaseChanged;
            Combat.HitConfirmed += OnHit;
        }

        private void OnEnable() => controls.Enable();

        private void OnDisable()
        {
            controls?.Disable();
            if (Combat.Phase != CombatPhase.Idle && Combat.Phase != CombatPhase.Interrupted)
                Report(Combat.Interrupt());
        }

        private void OnDestroy()
        {
            Combat.PhaseChanged -= OnPhaseChanged;
            Combat.HitConfirmed -= OnHit;
            if (localActions)
                Destroy(localActions);
        }

        private void Update()
        {
            if (Time.deltaTime > 0)
            {
                movement.Move(Time.deltaTime);
                Report(Combat.Advance(Time.deltaTime));
            }
            if (Combat.Phase == CombatPhase.Active)
                CheckContact();

            WorldInteractableNode nearest = Nearest();
            if (controls["Interact"].WasPerformedThisFrame() && nearest && nearest.Kind != StationKind.Target)
            {
                bool gathering = nearest.Kind == StationKind.Gathering;
                DomainActionResult result = gathering ? activities.Gather(1) : activities.Maintain();
                if (result == DomainActionResult.Success)
                    Interface.Notify(gathering ? "GATHERED" : "REPAIRED");
                else
                    Report(result);
            }
            if (controls["Attack"].WasPressedThisFrame() &&
                !(EventSystem.current && EventSystem.current.IsPointerOverGameObject()))
                Report(Combat.Attack());
            Interface.Refresh(Combat, Inventory, nearest);
        }

        private WorldInteractableNode Nearest()
        {
            WorldInteractableNode nearest = null;
            float best = float.PositiveInfinity;
            foreach (WorldInteractableNode station in Stations)
            {
                float distance = (station.transform.position - Resident.transform.position).sqrMagnitude;
                if (distance < best && station.InReach(Resident.transform))
                {
                    nearest = station;
                    best = distance;
                }
            }
            return nearest;
        }

        private void OnPhaseChanged(CombatPhaseChangedEvent change)
        {
            // A slow frame can cross the entire active window. Sample contact
            // on entry too, so the domain can still apply hitstop in that frame.
            if (change.Phase == CombatPhase.Active)
                CheckContact();
        }

        private void CheckContact()
        {
            foreach (WorldInteractableNode station in Stations)
            {
                if (station.Kind != StationKind.Target || !station.InReach(Resident.transform))
                    continue;
                DomainActionResult result = Combat.ConfirmHit(Combat.AttackInstanceId, station.name);
                // Sustained contact is expected. Only the first sample emits
                // confirmation, so repeated samples must not replace hit feedback.
                if (result != DomainActionResult.ERR_DUPLICATE_HIT_IGNORED)
                    Report(result);
            }
        }

        private void OnHit(CombatHitConfirmedEvent confirmation) => Interface.Notify("HIT");

        private void Report(DomainActionResult result)
        {
            if (result != DomainActionResult.Success)
                Interface.Notify(result.ToString());
        }
    }
}
