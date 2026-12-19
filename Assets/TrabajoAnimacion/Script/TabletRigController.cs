using UnityEngine;
using UnityEngine.Animations.Rigging;

[RequireComponent(typeof(TabletPickupController))]
[RequireComponent(typeof(PlayerStateMachine))]
public class TabletRigController : MonoBehaviour
{
    [Header("Constraints (hijos del Rig del Model)")]
    [SerializeField] private TwoBoneIKConstraint leftHandIK;
    [SerializeField] private TwoBoneIKConstraint rightHandIK;
    [SerializeField] private MultiAimConstraint headAim;

    [Header("Targets que mueve este script (si se dejan vacíos se cogen de los constraints)")]
    [SerializeField] private Transform leftHandTarget;
    [SerializeField] private Transform rightHandTarget;
    [SerializeField] private Transform headLookTarget;

    [Header("Agarre de las manos")]
    [Tooltip("Cuánto se meten las manos hacia el centro de la tablet desde sus bordes (m).")]
    [SerializeField] private float gripInset = 0f;
    [Tooltip("Rotación extra (grados) de la mano izquierda respecto a la tablet. Se ajusta mirando la mano.")]
    [SerializeField] private Vector3 leftHandEuler = Vector3.zero;
    [Tooltip("Rotación extra (grados) de la mano derecha respecto a la tablet.")]
    [SerializeField] private Vector3 rightHandEuler = Vector3.zero;
    [Tooltip("Peso de las manos durante el acercamiento. Eje X: 0 = empieza la recogida, 1 = llegada a la tablet.")]
    [SerializeField] private AnimationCurve reachCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
    [Tooltip("Segundos que tardan las manos en soltar el IK (mano izquierda tras agarrar, ambas al terminar).")]
    [SerializeField] private float releaseTime = 0.35f;
    [Tooltip("Distancia (m) a la que la mano debe estar de su objetivo para considerar que ha llegado.")]
    [SerializeField] private float reachTolerance = 0.08f;

    [Header("Mirada de la cabeza")]
    [Tooltip("Peso al consultar la tablet (Texting).")]
    [SerializeField, Range(0f, 1f)] private float readingLookWeight = 0.9f;
    [Tooltip("Peso mientras la recoge.")]
    [SerializeField, Range(0f, 1f)] private float pickupLookWeight = 0.7f;
    [Tooltip("Peso al estar cerca de una tablet sin recoger.")]
    [SerializeField, Range(0f, 1f)] private float nearbyLookWeight = 0.4f;
    [SerializeField] private bool lookAtNearbyTablet = true;
    [Tooltip("Velocidad a la que sube y baja el peso de la mirada (peso por segundo).")]
    [SerializeField] private float lookBlendSpeed = 3f;
    [Tooltip("Rapidez con la que el objetivo de la mirada sigue a la tablet.")]
    [SerializeField] private float lookTargetSmooth = 12f;

    private enum HandPhase { None, Reaching, Carrying, Stowing, Releasing }

    private TabletPickupController pickup;
    private PlayerStateMachine state;

    private HandPhase handPhase = HandPhase.None;
    private TabletInteractable reachTablet;
    private float handTimer;
    private float leftWeight;
    private float rightWeight;
    private float releaseLeftStart;
    private float releaseRightStart;
    private Vector3 stowFromPos;
    private Quaternion stowFromRot;
    private float headWeight;
    private bool aIsPlayerLeft;

    /// <summary>True cuando ambas manos han llegado a los bordes de la tablet.</summary>
    public bool HandsReached =>
        handPhase == HandPhase.Reaching
        && leftWeight >= 0.99f && rightWeight >= 0.99f
        && TipClose(leftHandIK, leftHandTarget)
        && TipClose(rightHandIK, rightHandTarget);

    private void Awake()
    {
        pickup = GetComponent<TabletPickupController>();
        state = GetComponent<PlayerStateMachine>();

        if (leftHandTarget == null && leftHandIK != null) leftHandTarget = leftHandIK.data.target;
        if (rightHandTarget == null && rightHandIK != null) rightHandTarget = rightHandIK.data.target;
        if (headLookTarget == null && headAim != null && headAim.data.sourceObjects.Count > 0)
            headLookTarget = headAim.data.sourceObjects[0].transform;

        string missing = "";
        if (leftHandIK == null) missing += " LeftHandIK";
        if (rightHandIK == null) missing += " RightHandIK";
        if (headAim == null) missing += " HeadAim";

        if (missing.Length > 0)
        {
            Debug.LogWarning("[TabletRigController] Faltan por asignar:" + missing +
                             ". Lo que falte no se animará.", this);
        }

        ValidateRig();

        ApplyWeights(0f, 0f);
    }

    private void ValidateRig()
    {
        CheckTwoBone(leftHandIK, "LeftHandIK");
        CheckTwoBone(rightHandIK, "RightHandIK");

        if (headAim != null && headLookTarget != null)
        {
            Transform constrained = headAim.data.constrainedObject;
            if (constrained != null && headLookTarget.IsChildOf(constrained))
            {
                Debug.LogWarning($"[TabletRigController] '{headLookTarget.name}' cuelga del hueso '{constrained.name}', " +
                                 "que es el que gira. Cuélgalo del objeto 'Rig'.", this);
            }
        }
    }

    private void CheckTwoBone(TwoBoneIKConstraint ik, string label)
    {
        if (ik == null) return;

        Transform root = ik.data.root;
        Transform target = ik.data.target;
        Transform hint = ik.data.hint;

        if (target == null)
        {
            Debug.LogWarning($"[TabletRigController] {label} no tiene Target asignado.", this);
        }
        else if (root != null && target.IsChildOf(root))
        {
            Debug.LogWarning($"[TabletRigController] El Target '{target.name}' de {label} cuelga del brazo '{root.name}'. " +
                             $"Arrástralo a '{ik.name}' (dentro del Rig), no a un hueso.", this);
        }

        if (hint != null && root != null && hint.IsChildOf(root))
        {
            Debug.LogWarning($"[TabletRigController] El Hint '{hint.name}' de {label} cuelga del brazo '{root.name}'. " +
                             $"Arrástralo a '{ik.name}' (dentro del Rig), no a un hueso.", this);
        }
    }

    private void OnEnable()
    {
        pickup.OnPickupStarted += HandlePickupStarted;
        pickup.OnTabletGrabbed += HandleTabletGrabbed;
        pickup.OnStowStarted += HandleStowStarted;
        pickup.OnPickupFinished += HandlePickupFinished;
    }

    private void OnDisable()
    {
        pickup.OnPickupStarted -= HandlePickupStarted;
        pickup.OnTabletGrabbed -= HandleTabletGrabbed;
        pickup.OnStowStarted -= HandleStowStarted;
        pickup.OnPickupFinished -= HandlePickupFinished;
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        UpdateHands(dt);
        UpdateHead(dt);
    }


    private void HandlePickupStarted(TabletInteractable tablet)
    {
        reachTablet = tablet;
        handPhase = HandPhase.Reaching;
        handTimer = 0f;
        leftWeight = 0f;
        rightWeight = 0f;
    }

    // La tablet ya está en la mano derecha: la izquierda se suelta, la derecha se queda con ella.
    private void HandleTabletGrabbed(TabletInteractable tablet)
    {
        handPhase = HandPhase.Carrying;
        handTimer = 0f;
    }

    private void HandleStowStarted(TabletInteractable tablet)
    {
        handPhase = HandPhase.Stowing;
        handTimer = 0f;

        if (rightHandTarget != null)
            rightHandTarget.GetPositionAndRotation(out stowFromPos, out stowFromRot);

        Vector3 dir = tablet.transform.position - transform.position; dir.y = 0f;
        Vector3 finalRight = dir.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(dir) * Vector3.right : transform.right;
        aIsPlayerLeft = Vector3.Dot(tablet.RightGripPoint - tablet.LeftGripPoint, finalRight) > 0f;

    }

private void HandlePickupFinished()
    {
        handPhase = HandPhase.Releasing;
        handTimer = 0f;
        releaseLeftStart = leftWeight;
        releaseRightStart = rightWeight;
    }


    private void UpdateHands(float dt)
    {
        switch (handPhase)
        {
            case HandPhase.Reaching:
                {
                    handTimer += dt;
                    float duration = Mathf.Max(0.05f, pickup.ReachDuration);
                    float w = Mathf.Clamp01(reachCurve.Evaluate(Mathf.Clamp01(handTimer / duration)));
                    leftWeight = w;
                    rightWeight = w;
                    if (reachTablet != null) PlaceHandTargets(reachTablet);
                    break;
                }

            case HandPhase.Carrying:
                handTimer += dt;
                leftWeight = Mathf.MoveTowards(leftWeight, 0f, dt / Mathf.Max(0.05f, releaseTime));
                // rightWeight se mantiene y el target de la derecha se queda quieto
                break;

            case HandPhase.Stowing:
                {
                    handTimer += dt;
                    float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(handTimer / Mathf.Max(0.05f, pickup.StowReachTime)));
                    PlaceStowTarget(k);
                    leftWeight = Mathf.MoveTowards(leftWeight, 0f, dt / Mathf.Max(0.05f, releaseTime));
                    break;
                }

            case HandPhase.Releasing:
                {
                    handTimer += dt;
                    float r = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(handTimer / Mathf.Max(0.05f, releaseTime)));
                    leftWeight = Mathf.Lerp(releaseLeftStart, 0f, r);
                    rightWeight = Mathf.Lerp(releaseRightStart, 0f, r);
                    if (r >= 1f)
                    {
                        handPhase = HandPhase.None;
                        reachTablet = null;
                    }
                    break;
                }

            default:
                leftWeight = 0f;
                rightWeight = 0f;
                break;
        }

        ApplyHandWeights(leftWeight, rightWeight);
    }

    private void PlaceHandTargets(TabletInteractable tablet)
    {
        if (leftHandTarget == null || rightHandTarget == null) return;

        Vector3 a = tablet.LeftGripPoint;    // borde con X local negativo de la tablet
        Vector3 b = tablet.RightGripPoint;   // borde con X local positivo

        bool aIsPlayerLeft = Vector3.Dot(b - a, transform.right) > 0f;
        Vector3 leftPoint = aIsPlayerLeft ? a : b;
        Vector3 rightPoint = aIsPlayerLeft ? b : a;

        Vector3 center = tablet.Center;
        if (gripInset > 0f)
        {
            leftPoint = Vector3.MoveTowards(leftPoint, center, gripInset);
            rightPoint = Vector3.MoveTowards(rightPoint, center, gripInset);
        }

        Quaternion baseRot = tablet.transform.rotation;
        leftHandTarget.SetPositionAndRotation(leftPoint, baseRot * Quaternion.Euler(leftHandEuler));
        rightHandTarget.SetPositionAndRotation(rightPoint, baseRot * Quaternion.Euler(rightHandEuler));
    }

    // Calcula dónde debe estar la mano para que la TABLET (que va pegada a ella) quede en la pose
    // de la espalda. Así no hay salto al pasarla al socket de la espalda.
    private void PlaceStowTarget(float k)
    {
        if (rightHandTarget == null || reachTablet == null) return;

        pickup.GetBackPose(out Vector3 backPos, out Quaternion backRot);

        Transform tip = rightHandIK != null ? rightHandIK.data.tip : null;
        Vector3 toPos = backPos;
        Quaternion toRot = backRot;

        if (tip != null)
        {
            Quaternion invTip = Quaternion.Inverse(tip.rotation);
            Vector3 tabletInHandPos = invTip * (reachTablet.transform.position - tip.position);
            Quaternion tabletInHandRot = invTip * reachTablet.transform.rotation;

            toRot = backRot * Quaternion.Inverse(tabletInHandRot);
            toPos = backPos - toRot * tabletInHandPos;
        }

        rightHandTarget.SetPositionAndRotation(
            Vector3.Lerp(stowFromPos, toPos, k),
            Quaternion.Slerp(stowFromRot, toRot, k));
    }

    private bool TipClose(TwoBoneIKConstraint ik, Transform target)
    {
        if (ik == null || target == null) return true;
        Transform tip = ik.data.tip;
        if (tip == null) return true;
        return (tip.position - target.position).sqrMagnitude <= reachTolerance * reachTolerance;
    }

    private void ApplyHandWeights(float left, float right)
    {
        if (leftHandIK != null) leftHandIK.weight = left;
        if (rightHandIK != null) rightHandIK.weight = right;
    }


    private void UpdateHead(float dt)
    {
        TabletInteractable look = null;
        float wanted = 0f;

        bool allowed = state.Current == PlayerState.Grounded || state.Current == PlayerState.PickingUp;

        if (allowed)
        {
            if (pickup.IsReading && pickup.CarriedTablet != null)
            {
                look = pickup.CarriedTablet;
                wanted = readingLookWeight;
            }
            else if (pickup.IsBusy && pickup.CarriedTablet != null)
            {
                look = pickup.CarriedTablet;
                wanted = pickupLookWeight;
            }
            else if (lookAtNearbyTablet && pickup.NearbyTablet != null)
            {
                look = pickup.NearbyTablet;
                wanted = nearbyLookWeight;
            }
        }

        if (look != null && headLookTarget != null)
        {
            Vector3 p = look.Center;

            if (headWeight < 0.01f)
                headLookTarget.position = p;
            else
                headLookTarget.position = Vector3.Lerp(headLookTarget.position, p, 1f - Mathf.Exp(-lookTargetSmooth * dt));
        }

        headWeight = Mathf.MoveTowards(headWeight, wanted, lookBlendSpeed * dt);
        if (headAim != null) headAim.weight = headWeight;
    }


    private void ApplyWeights(float hands, float head)
    {
        ApplyHandWeights(hands, hands);
        if (headAim != null) headAim.weight = head;
    }

    public void ResetRig()
    {
        handPhase = HandPhase.None;
        leftWeight = 0f;
        rightWeight = 0f;
        headWeight = 0f;
        reachTablet = null;
        ApplyWeights(0f, 0f);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        if (leftHandTarget != null) Gizmos.DrawWireSphere(leftHandTarget.position, 0.04f);
        if (rightHandTarget != null) Gizmos.DrawWireSphere(rightHandTarget.position, 0.04f);

        Gizmos.color = Color.cyan;
        if (headLookTarget != null) Gizmos.DrawWireSphere(headLookTarget.position, 0.06f);
    }
}