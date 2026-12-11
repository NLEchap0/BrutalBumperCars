using UnityEngine;

public class MainMenuController : MonoBehaviour
{
    public void StartGame()
    {
        SceneController.Instance.ChangeSceneToGame();
    }

    public void ChangeMasterVolume(float value)
    {
        AudioMixerController.Instance.SetMasterVolume(value);
    }

    public void ChangeMusicVolume(float value)
    {
        AudioMixerController.Instance.SetMusicVolume(value);
    }

    public void ChangeEffectsVolume(float value)
    {
        AudioMixerController.Instance.SetEffectsVolume(value);
    }
}