using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(BumperCarController))]
public class BumperCarHealth : MonoBehaviour
{
    private static readonly List<BumperCarHealth> activeCars = new List<BumperCarHealth>();
    public static IReadOnlyList<BumperCarHealth> AllCars => activeCars;

    public static event Action<BumperCarHealth> OnCarRegistered;
    public static event Action<BumperCarHealth> OnCarUnregistered;
    public static event Action<BumperCarHealth> OnCarIdentityUpdated;
    public static event Action<BumperCarHealth, float, float> OnAnyCarHealthChanged;

    private static readonly Color[] DefaultPlayerPalette =
    {
        new Color(0.16f, 0.72f, 1.00f), // P1 - Azzurro elettrico
        new Color(1.00f, 0.30f, 0.36f), // P2 - Rosso corallo
        new Color(0.22f, 0.90f, 0.52f), // P3 - Verde smeraldo
        new Color(1.00f, 0.76f, 0.16f), // P4 - Ambra
        new Color(0.76f, 0.40f, 1.00f), // P5 - Viola neon
        new Color(1.00f, 0.48f, 0.18f), // P6 - Arancio
        new Color(0.18f, 0.92f, 0.88f), // P7 - Ciano
        new Color(0.96f, 0.36f, 0.78f)  // P8 - Magenta
    };

    [Header("Identità Player")]
    [Tooltip("Spunta se questa auto è controllata dal giocatore umano locale.")]
    [SerializeField] private bool isLocalPlayer = false;
    [Min(0)]
    [Tooltip("Lascia 0 per assegnare automaticamente il numero (1, 2, 3...).")]
    [SerializeField] private int playerNumber = 0;
    [SerializeField] private bool useCustomColor = false;
    [SerializeField] private Color customColor = Color.white;

    [Header("Impostazioni Salute")]
    [Min(1f)]
    [SerializeField] private float maxHealth = 100f;
    [Min(0f)]
    [SerializeField] private float damageCooldown = 0.4f;

    [Header("Impostazioni Respawn")]
    [SerializeField] private bool autoRespawnOnDeath = true;
    [Min(0f)]
    [SerializeField] private float respawnDelay = 1.5f;
    [Min(0f)]
    [SerializeField] private float postRespawnInvulnerability = 1.5f;

    [Header("Impostazioni Danno da Collisione")]
    [Min(0f)]
    [SerializeField] private float minimumImpactSpeed = 4f;
    [Min(0f)]
    [SerializeField] private float speedToDamageMultiplier = 3.5f;
    [Min(0f)]
    [SerializeField] private float tieSpeedThreshold = 0.5f;

    private Rigidbody vehicleRigidbody;
    private BumperCarController carController;

    private Vector3 spawnPosition;
    private Quaternion spawnRotation;

    private float currentHealth;
    private float lastDamageTimestamp = float.NegativeInfinity;
    private float invulnerableUntilTimestamp = float.NegativeInfinity;
    private Vector3 lastPhysicsVelocity;
    private Coroutine respawnCoroutine;

    public int PlayerNumber => playerNumber;
    public bool IsLocalPlayer => isLocalPlayer;
    public string DisplayName => $"PLAYER {playerNumber}";
    public Color PlayerColor { get; private set; }
    public float CurrentHealth => currentHealth;
    public float MaxHealth => maxHealth;
    public float NormalizedHealth => maxHealth > 0f ? currentHealth / maxHealth : 0f;
    public bool IsDead => currentHealth <= 0f;

    public event Action<float, float> OnHealthChanged;
    public event Action<float, bool> OnDamageTaken;
    public event Action<float, bool> OnDamageDealt;
    public event Action OnVehicleDestroyed;
    public event Action OnVehicleRespawned;

    private void Awake()
    {
        vehicleRigidbody = GetComponent<Rigidbody>();
        carController = GetComponent<BumperCarController>();

        spawnPosition = transform.position;
        spawnRotation = transform.rotation;
        currentHealth = maxHealth;

        if (!isLocalPlayer)
            isLocalPlayer = DetectLocalPlayerComponent();
    }

    private void OnEnable()
    {
        if (!activeCars.Contains(this))
        {
            activeCars.Add(this);
            AssignNumberAndColorIfNeeded();
            OnCarRegistered?.Invoke(this);
        }
    }

    private void OnDisable()
    {
        if (respawnCoroutine != null)
        {
            StopCoroutine(respawnCoroutine);
            respawnCoroutine = null;
        }

        if (activeCars.Remove(this))
            OnCarUnregistered?.Invoke(this);
    }

    private void AssignNumberAndColorIfNeeded()
    {
        if (playerNumber <= 0)
        {
            int candidate = 1;
            while (IsNumberAlreadyTaken(candidate))
                candidate++;

            playerNumber = candidate;
        }

        if (useCustomColor)
        {
            PlayerColor = customColor;
        }
        else
        {
            int paletteIndex = Mathf.Abs(playerNumber - 1) % DefaultPlayerPalette.Length;
            PlayerColor = DefaultPlayerPalette[paletteIndex];
        }
    }

    private bool IsNumberAlreadyTaken(int number)
    {
        for (int i = 0; i < activeCars.Count; i++)
        {
            if (activeCars[i] != this && activeCars[i].playerNumber == number)
                return true;
        }
        return false;
    }

    private bool DetectLocalPlayerComponent()
    {
        MonoBehaviour[] behaviours = GetComponents<MonoBehaviour>();
        for (int i = 0; i < behaviours.Length; i++)
        {
            if (behaviours[i] == null)
                continue;

            string typeName = behaviours[i].GetType().Name;
            if (typeName.IndexOf("Player", StringComparison.OrdinalIgnoreCase) >= 0 &&
                typeName.IndexOf("Health", StringComparison.OrdinalIgnoreCase) < 0 &&
                typeName.IndexOf("Bot", StringComparison.OrdinalIgnoreCase) < 0 &&
                typeName.IndexOf("AI", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return true;
            }
        }
        return false;
    }

    private void FixedUpdate()
    {
        lastPhysicsVelocity = vehicleRigidbody.linearVelocity;
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (IsDead || collision.rigidbody == null)
            return;

        if (!collision.rigidbody.TryGetComponent(out BumperCarHealth otherCar))
            return;

        if (otherCar.IsDead || GetInstanceID() > otherCar.GetInstanceID())
            return;

        ResolveCarVsCarCollision(this, otherCar);
    }

    private static void ResolveCarVsCarCollision(BumperCarHealth carA, BumperCarHealth carB)
    {
        Vector3 centerOfMassA = carA.vehicleRigidbody.worldCenterOfMass;
        Vector3 centerOfMassB = carB.vehicleRigidbody.worldCenterOfMass;

        Vector3 dirAtoB = (centerOfMassB - centerOfMassA).normalized;
        Vector3 dirBtoA = -dirAtoB;

        float speedATowardB = Mathf.Max(0f, Vector3.Dot(carA.lastPhysicsVelocity, dirAtoB));
        float speedBTowardA = Mathf.Max(0f, Vector3.Dot(carB.lastPhysicsVelocity, dirBtoA));

        float speedDifference = Mathf.Abs(speedATowardB - speedBTowardA);
        if (speedDifference < carA.tieSpeedThreshold)
            return;

        BumperCarHealth attacker = speedATowardB > speedBTowardA ? carA : carB;
        BumperCarHealth defender = attacker == carA ? carB : carA;
        float attackerImpactSpeed = Mathf.Max(speedATowardB, speedBTowardA);

        if (attackerImpactSpeed < attacker.minimumImpactSpeed)
            return;

        float calculatedDamage = speedDifference * attacker.speedToDamageMultiplier;
        defender.TakeDamage(calculatedDamage, attacker);
    }

    public void TakeDamage(float amount)
    {
        TakeDamage(amount, null);
    }

    public void TakeDamage(float amount, BumperCarHealth attacker)
    {
        if (IsDead || amount <= 0f)
            return;

        if (Time.time < invulnerableUntilTimestamp)
            return;

        if (Time.time - lastDamageTimestamp < damageCooldown)
            return;

        float previousHealth = currentHealth;
        currentHealth = Mathf.Clamp(currentHealth - amount, 0f, maxHealth);
        float actualDamage = previousHealth - currentHealth;

        if (actualDamage <= 0f)
            return;

        lastDamageTimestamp = Time.time;
        NotifyHealthChanged();

        bool causedDeath = IsDead;

        if (causedDeath)
            OnVehicleDestroyed?.Invoke();

        // Notifica prima attaccante e difensore: in training il difensore
        // potrebbe chiudere subito l'episodio e resettare la salute.
        if (attacker != null)
            attacker.NotifyDamageDealt(actualDamage, causedDeath);

        OnDamageTaken?.Invoke(actualDamage, causedDeath);

        // Avvia il respawn temporizzato solo se l'auto è ancora morta
        // (cioè non è già stata resettata da un EndEpisode in training).
        if (causedDeath && IsDead && autoRespawnOnDeath && respawnCoroutine == null)
            respawnCoroutine = StartCoroutine(RespawnRoutine());
    }

    private void NotifyDamageDealt(float damageAmount, bool causedKill)
    {
        OnDamageDealt?.Invoke(damageAmount, causedKill);
    }

    private IEnumerator RespawnRoutine()
    {
        if (respawnDelay > 0f)
            yield return new WaitForSeconds(respawnDelay);

        RespawnNow();
        respawnCoroutine = null;
    }

    public void RespawnNow()
    {
        carController.ResetForEpisode(spawnPosition, spawnRotation);
        ResetHealth();
        invulnerableUntilTimestamp = Time.time + postRespawnInvulnerability;
        OnVehicleRespawned?.Invoke();
    }

    public void ResetForEpisode()
    {
        if (respawnCoroutine != null)
        {
            StopCoroutine(respawnCoroutine);
            respawnCoroutine = null;
        }

        invulnerableUntilTimestamp = float.NegativeInfinity;
        lastPhysicsVelocity = Vector3.zero;
        ResetHealth();
    }

    public void SetSpawnPoint(Vector3 newPosition, Quaternion newRotation)
    {
        spawnPosition = newPosition;
        spawnRotation = newRotation;
    }

    public void SetAsLocalPlayer(bool local, int number = 0)
    {
        isLocalPlayer = local;
        if (number > 0)
            playerNumber = number;

        AssignNumberAndColorIfNeeded();

        if (isActiveAndEnabled)
            OnCarIdentityUpdated?.Invoke(this);
    }

    public void ResetHealth()
    {
        currentHealth = maxHealth;
        lastDamageTimestamp = float.NegativeInfinity;
        NotifyHealthChanged();
    }

    private void NotifyHealthChanged()
    {
        OnHealthChanged?.Invoke(currentHealth, maxHealth);
        OnAnyCarHealthChanged?.Invoke(this, currentHealth, maxHealth);
    }
}