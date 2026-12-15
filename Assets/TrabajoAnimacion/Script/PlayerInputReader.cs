using UnityEngine;


[DefaultExecutionOrder(-100)] 
public class PlayerInputReader : MonoBehaviour
{
    [Header("Teclas")]
    [SerializeField] private KeyCode runKey = KeyCode.LeftShift;
    [SerializeField] private KeyCode interactKey = KeyCode.E;    
    [SerializeField] private KeyCode climbKey = KeyCode.Space;   
    [SerializeField] private KeyCode dropKey = KeyCode.C;        

    public Vector2 Move { get; private set; }

    public bool RunHeld { get; private set; }
    public bool JumpPressed { get; private set; }     
    public bool JumpHeld { get; private set; }        
    public bool InteractPressed { get; private set; }
    public bool ClimbPressed { get; private set; }
    public bool DropPressed { get; private set; }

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

    public void SetBlocked(bool value)
    {
        Blocked = value;
        if (value) ClearInput();
    }
}