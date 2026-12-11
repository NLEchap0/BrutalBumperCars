using UnityEngine;
using UnityEngine.InputSystem;

public class GameMenusController : MonoBehaviour
{
    private bool menuOpen = false;
    private bool settingsOpen = false;
    private bool commandsOpen = false;
    private bool confirmExitOpen = false;

    private Vector2 originalAnchorMin;
    private Vector2 originalAnchorMax;
    private Vector2 originalPivot;
    private Vector2 originalPosition;
    private Vector2 originalSize;

    [SerializeField]
    private GameObject gameMenus;
    [SerializeField]
    private GameObject buttons;

    [SerializeField]
    private CameraLookController cameraLookController;
    [SerializeField]
    private PlayerCarInput playerCarInput;

    [SerializeField]
    private RectTransform bg;
    [SerializeField]
    private GameObject settingsMenu;
    [SerializeField]
    private GameObject commandsMenu;
    [SerializeField]
    private GameObject confirmExitMenu;


    private void Awake()
    {
        originalAnchorMin = bg.anchorMin;
        originalAnchorMax = bg.anchorMax;
        originalPivot = bg.pivot;
        originalPosition = bg.anchoredPosition;
        originalSize = bg.sizeDelta;
    }

    private void Update()
    {
        if (Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            OpenMenu();
        }
    }

    public void OpenMenu()
    {
        if (!menuOpen)
        {
            menuOpen = !menuOpen;
            cameraLookController.SetLookEnabled(!menuOpen);
            playerCarInput.enabled = !menuOpen;
            gameMenus.SetActive(menuOpen);
        }
        else if (!settingsOpen || !commandsOpen || !confirmExitOpen)
        {
            CloseMenu();
        }
    }

    public void CloseMenu()
    {
        menuOpen = !menuOpen;
        cameraLookController.SetLookEnabled(!menuOpen);
        playerCarInput.enabled = !menuOpen;
        gameMenus.SetActive(menuOpen);
    }
    public void OpenSettings()
    {
        if (menuOpen) 
        {
            settingsOpen = !settingsOpen;
            buttons.SetActive(!settingsOpen);
            ResizeBackground();
            settingsMenu.SetActive(menuOpen);
        }
    }

    public void CloseSettings()
    {
        if (menuOpen)
        {
            settingsOpen = !settingsOpen;
            buttons.SetActive(!settingsOpen);
            RestoreBackground();
            settingsMenu.SetActive(settingsOpen);
        }
    }

    public void OpenCommands() 
    {
        if (menuOpen) 
        {
            settingsOpen = !settingsOpen;
            commandsOpen = !commandsOpen;
            settingsMenu.SetActive(settingsOpen);
            commandsMenu.SetActive(commandsOpen);
        }
    }

    public void CloseCommands()
    {
        if (menuOpen)
        {
            settingsOpen = !settingsOpen;
            commandsOpen = !commandsOpen;
            settingsMenu.SetActive(settingsOpen);
            commandsMenu.SetActive(commandsOpen);
        }
    }

    public void OpenConfirmExit()
    {
        if (menuOpen)
        {
            confirmExitOpen = !confirmExitOpen;
            buttons.SetActive(!confirmExitOpen);
            confirmExitMenu.SetActive(confirmExitOpen);
        }
    }

    public void CloseConfirmExit()
    {
        if (menuOpen)
        {
            confirmExitOpen = !confirmExitOpen;
            buttons.SetActive(!confirmExitOpen);
            confirmExitMenu.SetActive(confirmExitOpen);
        }
    }

    public void RetrunToMenuScene()
    {
        if (menuOpen) 
        {
            confirmExitOpen = !confirmExitOpen;
            menuOpen = !menuOpen;
            buttons.SetActive(!confirmExitOpen);
            confirmExitMenu.SetActive(confirmExitOpen);
            gameMenus.SetActive(menuOpen);

            SceneController.Instance.ChangeSceneToMenu();
        }
    }

    private void ResizeBackground()
    {
        bg.anchorMin = new Vector2(0f, 0f);
        bg.anchorMax = new Vector2(1f, 1f);

        bg.pivot = new Vector2(0f, 1f);

        bg.offsetMin = Vector2.zero;
        bg.offsetMax = Vector2.zero;
    }

    private void RestoreBackground()
    {
        bg.anchorMin = originalAnchorMin;
        bg.anchorMax = originalAnchorMax;

        bg.pivot = originalPivot;

        bg.sizeDelta = originalSize;
        bg.anchoredPosition = originalPosition;
    }

}
