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

    #region Costanti Bilanciamento Combattimento
    private const float MaxHealthValue = 100f;
    private const float DamageCooldownSeconds = 0.4f;
    private const float MinimumImpactSpeed = 4.0f;
    private const float SpeedToDamageMultiplier = 2.6f;
    private const float MaxDamagePerHit = 65f;
    private const float TieRamScoreThreshold = 2.0f;
    private const float FlankBonusMultiplier = 1.2f;
    private const float MutualHeadOnDamageScale = 0.4f;
    private const float MutualHeadOnMaxDamageRatio = 0.6f;
    private const float HeadOnRecoilDamageScale = 0.3f;
    private const float HeadOnRecoilMaxDamageRatio = 0.35f;
    #endregion

    [Header("Identità Player")]
    [Tooltip("Spunta se questa auto è controllata dal giocatore umano locale.")]
    [SerializeField] private bool isLocalPlayer = false;
    [Min(0)]
    [Tooltip("Lascia 0 per assegnare automaticamente il numero (1, 2, 3...).")]
    [SerializeField] private int playerNumber = 0;
    [SerializeField] private bool useCustomColor = false;
    [SerializeField] private Color customColor = Color.white;

    [Header("Impostazioni Respawn")]
    [SerializeField] private bool autoRespawnOnDeath = true;
    [Min(0f)]
    [SerializeField] private float respawnDelay = 1.5f;
    [Min(0f)]
    [SerializeField] private float postRespawnInvulnerability = 1.5f;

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
    public float MaxHealth => MaxHealthValue;
    public float NormalizedHealth => MaxHealthValue > 0f ? currentHealth / MaxHealthValue : 0f;
    public bool IsDead => currentHealth <= 0f;

    public event Action<float, float> OnHealthChanged;
    public event Action<float, bool> OnDamageTaken;
    public event Action<float, bool> OnDamageDealt;
    public event Action OnVehicleDestroyed;
    public event Action OnVehicleRespawned;

    private struct DamageApplicationResult
    {
        public bool Applied;
        public float ActualDamage;
        public bool CausedDeath;
    }

    private void Awake()
    {
        vehicleRigidbody = GetComponent<Rigidbody>();
        carController = GetComponent<BumperCarController>();

        spawnPosition = transform.position;
        spawnRotation = transform.rotation;
        currentHealth = MaxHealthValue;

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

        Vector3 deltaAB = centerOfMassB - centerOfMassA;
        if (deltaAB.sqrMagnitude < 0.0001f)
            return;

        Vector3 dirAtoB = deltaAB.normalized;
        Vector3 dirBtoA = -dirAtoB;

        // Velocità reale di chiusura lungo la linea di impatto: evita danni falsi sui tamponamenti lenti.
        float closingSpeed = Vector3.Dot(carA.lastPhysicsVelocity - carB.lastPhysicsVelocity, dirAtoB);
        if (closingSpeed < MinimumImpactSpeed)
            return;

        float speedATowardB = Mathf.Max(0f, Vector3.Dot(carA.lastPhysicsVelocity, dirAtoB));
        float speedBTowardA = Mathf.Max(0f, Vector3.Dot(carB.lastPhysicsVelocity, dirBtoA));

        // Chi impatta col muso ha vantaggio rispetto a chi subisce sul fianco o sul retro.
        float noseAlignA = Mathf.Clamp01(Vector3.Dot(carA.transform.forward, dirAtoB));
        float noseAlignB = Mathf.Clamp01(Vector3.Dot(carB.transform.forward, dirBtoA));

        float ramScoreA = speedATowardB * (0.5f + 0.5f * noseAlignA);
        float ramScoreB = speedBTowardA * (0.5f + 0.5f * noseAlignB);

        float scoreDiff = Mathf.Abs(ramScoreA - ramScoreB);

        // 1. Frontale alla pari: danno reciproco moderato a entrambi.
        if (scoreDiff < TieRamScoreThreshold)
        {
            float mutualDamage = Mathf.Min(
                MaxDamagePerHit * MutualHeadOnMaxDamageRatio,
                closingSpeed * SpeedToDamageMultiplier * MutualHeadOnDamageScale);

            ApplyMutualCollisionDamage(carA, carB, mutualDamage, mutualDamage);
            return;
        }

        // 2. Attaccante prevalente (T-bone, tamponamento forte o frontale vinto in velocità).
        BumperCarHealth attacker = ramScoreA > ramScoreB ? carA : carB;
        BumperCarHealth defender = attacker == carA ? carB : carA;
        float defenderSpeedTowardAttacker = attacker == carA ? speedBTowardA : speedATowardB;
        float defenderNoseAlign = attacker == carA ? noseAlignB : noseAlignA;

        // Bonus fino a +20% per impatto pulito sul fianco o sul retro (T-bone).
        float flankBonus = Mathf.Lerp(FlankBonusMultiplier, 1.0f, defenderNoseAlign);
        float defenderDamage = Mathf.Min(
            MaxDamagePerHit,
            closingSpeed * SpeedToDamageMultiplier * flankBonus);

        // Leggero contraccolpo solo se anche il difensore stava caricando frontalmente.
        float recoilDamage = 0f;
        if (defenderSpeedTowardAttacker >= MinimumImpactSpeed && defenderNoseAlign > 0.5f)
        {
            recoilDamage = Mathf.Min(
                MaxDamagePerHit * HeadOnRecoilMaxDamageRatio,
                defenderSpeedTowardAttacker * SpeedToDamageMultiplier * HeadOnRecoilDamageScale);
        }

        ApplyMutualCollisionDamage(attacker, defender, recoilDamage, defenderDamage);
    }

    private static void ApplyMutualCollisionDamage(
        BumperCarHealth carA,
        BumperCarHealth carB,
        float damageToA,
        float damageToB)
    {
        DamageApplicationResult resultA = damageToA > 0f ? carA.ApplyDamageRaw(damageToA) : default;
        DamageApplicationResult resultB = damageToB > 0f ? carB.ApplyDamageRaw(damageToB) : default;

        // Notifica prima tutti i danni inflitti, poi quelli subiti (evita che un EndEpisode sposti reward al turno dopo).
        if (resultB.Applied)
            carA.NotifyDamageDealt(resultB.ActualDamage, resultB.CausedDeath);

        if (resultA.Applied)
            carB.NotifyDamageDealt(resultA.ActualDamage, resultA.CausedDeath);

        if (resultA.Applied)
            carA.FinalizeDamageTaken(resultA);

        if (resultB.Applied)
            carB.FinalizeDamageTaken(resultB);
    }

    public void TakeDamage(float amount)
    {
        TakeDamage(amount, null);
    }

    public void TakeDamage(float amount, BumperCarHealth attacker)
    {
        DamageApplicationResult result = ApplyDamageRaw(amount);
        if (!result.Applied)
            return;

        if (attacker != null)
            attacker.NotifyDamageDealt(result.ActualDamage, result.CausedDeath);

        FinalizeDamageTaken(result);
    }

    private DamageApplicationResult ApplyDamageRaw(float amount)
    {
        if (IsDead || amount <= 0f)
            return default;

        if (Time.fixedTime < invulnerableUntilTimestamp)
            return default;

        if (Time.fixedTime - lastDamageTimestamp < DamageCooldownSeconds)
            return default;

        float previousHealth = currentHealth;
        currentHealth = Mathf.Clamp(currentHealth - amount, 0f, MaxHealthValue);
        float actualDamage = previousHealth - currentHealth;

        if (actualDamage <= 0f)
            return default;

        lastDamageTimestamp = Time.fixedTime;
        NotifyHealthChanged();

        bool causedDeath = IsDead;
        if (causedDeath)
            OnVehicleDestroyed?.Invoke();

        return new DamageApplicationResult
        {
            Applied = true,
            ActualDamage = actualDamage,
            CausedDeath = causedDeath
        };
    }

    private void FinalizeDamageTaken(DamageApplicationResult result)
    {
        OnDamageTaken?.Invoke(result.ActualDamage, result.CausedDeath);

        if (result.CausedDeath && IsDead && autoRespawnOnDeath && respawnCoroutine == null)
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
        invulnerableUntilTimestamp = Time.fixedTime + postRespawnInvulnerability;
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
        currentHealth = MaxHealthValue;
        lastDamageTimestamp = float.NegativeInfinity;
        NotifyHealthChanged();
    }

    private void NotifyHealthChanged()
    {
        OnHealthChanged?.Invoke(currentHealth, MaxHealthValue);
        OnAnyCarHealthChanged?.Invoke(this, currentHealth, MaxHealthValue);
    }
}