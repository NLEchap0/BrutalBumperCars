using UnityEngine;
using UnityEngine.InputSystem;

public class GameMenusController : MonoBehaviour
{
    private bool menuOpen = false;
    private bool settingsOpen = false;

    [SerializeField]
    private GameObject gameMenus;
    [SerializeField]
    private CameraLookController cameraLookController;
    [SerializeField]
    private PlayerCarInput playerCarInput;

    [SerializeField]
    private GameObject bg;
    [SerializeField]
    private GameObject settingsMenu;

    private void Update()
    {
        if (Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            if (!menuOpen)
            {
                menuOpen = true;
                cameraLookController.SetLookEnabled(!menuOpen);
                playerCarInput.enabled = !menuOpen;
                gameMenus.SetActive(menuOpen);
            }
            else if(!settingsOpen)
            {
                menuOpen = false;
                cameraLookController.SetLookEnabled(!menuOpen);
                playerCarInput.enabled = !menuOpen;
                gameMenus.SetActive(menuOpen);
            }
        }
    }

    private void OpenSettings()
    {
        if (menuOpen) 
        { 
            
        }
    }

}
