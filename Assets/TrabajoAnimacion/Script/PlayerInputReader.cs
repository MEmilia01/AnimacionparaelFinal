using UnityEngine;

/// <summary>
/// Lee TODAS las entradas del jugador en un único sitio.
/// El resto de scripts (PlayerController, cornisa, tablet...) preguntan aquí.
///
/// Se llama PlayerInputReader (y no PlayerInput) para no chocar con la clase
/// PlayerInput del paquete del nuevo Input System de Unity.
///
/// Usa el Input Manager antiguo: Project Settings > Player >
/// Active Input Handling = "Both" o "Input Manager (Old)".
/// </summary>
[DefaultExecutionOrder(-100)] // se ejecuta antes que el resto: todos ven la entrada de este frame
public class PlayerInputReader : MonoBehaviour
{
    [Header("Teclas")]
    [SerializeField] private KeyCode runKey = KeyCode.LeftShift;
    [SerializeField] private KeyCode interactKey = KeyCode.E;     // recoger la tablet
    [SerializeField] private KeyCode climbKey = KeyCode.Space;    // subir la cornisa estando colgado
    [SerializeField] private KeyCode dropKey = KeyCode.C;         // soltarse de la cornisa

    /// <summary>Ejes de movimiento (x = lateral, y = adelante/atrás), magnitud máxima 1.</summary>
    public Vector2 Move { get; private set; }

    public bool RunHeld { get; private set; }
    public bool JumpPressed { get; private set; }      // solo el frame en que se pulsa
    public bool JumpHeld { get; private set; }         // mientras se mantiene
    public bool InteractPressed { get; private set; }
    public bool ClimbPressed { get; private set; }
    public bool DropPressed { get; private set; }

    /// <summary>Si está bloqueado, todas las entradas valen 0/false.</summary>
    public bool Blocked { get; private set; }

    private void Update()
    {
        if (Blocked)
        {
            ClearInput();
            return;
        }

        Vector2 raw = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
        Move = Vector2.ClampMagnitude(raw, 1f);

        RunHeld = Input.GetKey(runKey);
        JumpPressed = Input.GetButtonDown("Jump");
        JumpHeld = Input.GetButton("Jump");
        InteractPressed = Input.GetKeyDown(interactKey);
        ClimbPressed = Input.GetKeyDown(climbKey);
        DropPressed = Input.GetKeyDown(dropKey);
    }

    /// <summary>Pone todas las entradas a cero (usar al devolver el control).</summary>
    public void ClearInput()
    {
        Move = Vector2.zero;
        RunHeld = false;
        JumpPressed = false;
        JumpHeld = false;
        InteractPressed = false;
        ClimbPressed = false;
        DropPressed = false;
    }

    /// <summary>Bloquea/desbloquea las entradas (por ejemplo durante el ragdoll).</summary>
    public void SetBlocked(bool value)
    {
        Blocked = value;
        if (value) ClearInput();
    }
}