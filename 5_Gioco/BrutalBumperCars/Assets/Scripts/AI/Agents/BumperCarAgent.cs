using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using Unity.MLAgents.Policies;
using UnityEngine.InputSystem;

[RequireComponent(typeof(BumperCarController))]
[RequireComponent(typeof(BumperCarHealth))]
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(BehaviorParameters))]
[RequireComponent(typeof(DecisionRequester))]
public class BumperCarAgent : Agent
{
    #region Costanti di Configurazione Training

    // Normalizzazione osservazioni & Radar Multi-Bersaglio (3 avversari più vicini)
    private const int MaxRadarTargets = 3;
    private const float ReferenceSpeed = 24f;
    private const float ReferenceAngularSpeed = 4f;
    private const float RadarReferenceDistance = 60f;
    private const float TargetScanInterval = 0.1f;
    private const float LineOfSightVerticalOffset = 0.5f;

    // Gestione episodi e spawn (Training)
    private const int MaxEpisodeSteps = 2250; // 45s a 50 Hz (adatto a 250 HP)
    private const bool RandomizeSpawnYawInTraining = true;
    private const bool EndEpisodeOnDeathInTraining = true;

    // Pressione temporale, anti-siccità & anti-orbita (rileva anche orbite a scatti)
    private const float BaseTimePenalty = 0.0008f;
    private const float CombatDroughtGraceTime = 4.0f;
    private const float CombatDroughtMaxTime = 10.0f;
    private const float CombatDroughtMaxMultiplier = 3.0f;
    private const float LowHpCombatDroughtMaxMultiplier = 1.5f;
    private const float OrbitDecayRate = 0.22f; // Costante di tempo ~4.5s
    private const float OrbitNormalizationRadians = 4.71f; // 270° (1.5 * PI)
    private const float OrbitPenaltyThreshold = 0.65f; // Scatta oltre ~175° netti accumulati senza colpire
    private const float OrbitPenaltyGraceTime = 3.0f;
    private const float OrbitMaxPenalty = 0.002f;

    // Movimento minimo & stallo
    private const float MinActivePlanarSpeed = 6.0f;
    private const float LowSpeedMaxPenalty = 0.003f;
    private const float ReversePenalty = 0.0015f;

    // Logica HP tattica & attacco opportunistico sul fianco
    private const float BaseDefensiveHealthThreshold = 0.35f;
    private const float DefensiveThresholdAggressionShift = 0.10f; // [-1 -> 0.45, +1 -> 0.25]
    private const float CriticalTargetHealthThreshold = 0.30f;
    private const float WoundedTargetHealthThreshold = 0.50f;
    private const float OpportunisticFlankMaxDistance = 28f;
    private const float OpportunisticFlankMaxTargetNoseDot = 0.35f; // Fianco o retro del bersaglio
    private const float ExposedFlankBonusMeters = 5f;
    private const float SameFloorMaxHeightDiff = 2.5f;
    private const float ApproachRewardPerMeter = 0.015f;
    private const float MaxDistanceDeltaPerStep = 1.0f;
    private const float MinSpeedForApproachBonus = 6.0f;
    private const float DriftTurnBonus = 0.0012f;
    private const float MinSpeedForDriftBonus = 10.0f;

    // Penalità - Collisioni & Anti-Incastro
    private const float ObstacleCollisionPenalty = 0.05f;
    private const float ObstacleHitCooldown = 0.5f;
    private const float ObstacleStayPenalty = 0.004f;
    private const float MaxObstacleStuckTime = 2.5f;
    private const float ObstacleStuckPenalty = 1.0f;
    private const float GeneralStuckSpeedThreshold = 2.0f;
    private const float MaxGeneralStuckTime = 4.0f;
    private const float GeneralStuckPenalty = 1.0f;

    // Ricompense e Penalità - Combattimento (normalizzate su MaxHealth)
    private const float BaseFullHealthDamageDealtReward = 6.0f;
    private const float BaseFullHealthDamageTakenPenalty = 3.5f;
    private const float CleanFlankHitBonusMultiplier = 1.25f;
    private const float LowSelfHealthCleanHitBonusMultiplier = 1.25f;
    private const float WoundedTargetHitBonusMultiplier = 1.30f;
    private const float LowSelfHealthDamageTakenMultiplier = 1.35f;
    private const float BaseKillReward = 5.0f;
    private const float BaseDeathPenalty = 4.5f;
    private const float AggressionRewardModulation = 0.20f;

    // Stabilità e fluidità della guida
    private const float ThrottleChangePenalty = 0.0008f;
    private const float SteerChangePenalty = 0.0025f; // Quadratica: punisce gli scatti, non le curve fluide
    private const float DirectionSwitchPenalty = 0.008f;
    private const float DirectionSwitchThreshold = 0.25f;

    // Controllo avanzamento
    private const float ProgressCheckInterval = 1.0f;
    private const float MinimumProgressDistance = 3.0f;
    private const float LowProgressPenalty = 0.04f;

    #endregion

    private struct RadarTargetSlot
    {
        public BumperCarHealth Health;
        public Rigidbody Body;
        public float Distance;
        public bool HasLOS;
    }

    [Header("Debug guida")]
    [SerializeField] private bool debugDriving = false;

    private BumperCarController car;
    private BumperCarHealth health;
    private Rigidbody body;
    private BumperCarHealth[] arenaCars;
    private int obstacleLayerMask;

    private Vector3 initialPosition;
    private Quaternion initialRotation;

    // Personalità [-1 = flanker/tattico, +1 = brawler aggressivo]
    private float aggressionProfile;

    private float lastThrottle;
    private float lastSteer;

    // Radar 3 avversari più vicini (zero allocazioni GC)
    private readonly RadarTargetSlot[] radarTargets = new RadarTargetSlot[MaxRadarTargets];
    private float nextTargetScanTime;

    // Stato anti-orbita, siccità combattimento & shaping
    private float lastDamageDealtTime;
    private float orbitNetRadians;
    private float orbitAccumulator;
    private BumperCarHealth lastShapedTarget;
    private float lastShapedDistance;

    private Vector3 lastProgressPosition;
    private float nextProgressCheckTime;

    private float lastObstacleHitTime = float.NegativeInfinity;
    private float lastObstacleStayFixedTime = float.NegativeInfinity;
    private float obstacleStuckDuration;
    private float generalStuckDuration;

    private float nextDebugTime;

    public override void Initialize()
    {
        car = GetComponent<BumperCarController>();
        health = GetComponent<BumperCarHealth>();
        body = GetComponent<Rigidbody>();

        initialPosition = transform.position;
        initialRotation = transform.rotation;

        obstacleLayerMask = LayerMask.GetMask("Obstacle");

        if (Academy.Instance.IsCommunicatorOn && transform.parent != null)
        {
            arenaCars = transform.parent.GetComponentsInChildren<BumperCarHealth>(true);
        }

        if (health != null)
        {
            health.OnDamageTaken += HandleDamageTaken;
            health.OnDamageDealtDetailed += HandleDamageDealtDetailed;
        }

        aggressionProfile = AssignMatchAggressionProfile();
        MaxStep = Academy.Instance.IsCommunicatorOn ? MaxEpisodeSteps : 0;
    }

    private void OnDestroy()
    {
        if (health != null)
        {
            health.OnDamageTaken -= HandleDamageTaken;
            health.OnDamageDealtDetailed -= HandleDamageDealtDetailed;
        }
    }

    public override void OnEpisodeBegin()
    {
        lastThrottle = 0f;
        lastSteer = 0f;

        ClearRadarSlots();
        nextTargetScanTime = float.NegativeInfinity;
        lastShapedTarget = null;
        lastShapedDistance = 0f;

        lastDamageDealtTime = Time.fixedTime;
        orbitNetRadians = 0f;
        orbitAccumulator = 0f;

        lastObstacleHitTime = float.NegativeInfinity;
        lastObstacleStayFixedTime = float.NegativeInfinity;
        obstacleStuckDuration = 0f;
        generalStuckDuration = 0f;

        Quaternion spawnRotation = initialRotation;
        float? trainingStartHealth = null;

        if (Academy.Instance.IsCommunicatorOn)
        {
            if (RandomizeSpawnYawInTraining)
                spawnRotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);

            aggressionProfile = Random.Range(-1f, 1f);
            trainingStartHealth = SampleTrainingStartingHealth();
        }

        car.ResetForEpisode(initialPosition, spawnRotation);

        if (health != null)
        {
            health.ResetForEpisode(false, trainingStartHealth);
        }

        lastProgressPosition = initialPosition;
        nextProgressCheckTime = Time.fixedTime + ProgressCheckInterval;
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        RefreshRadarIfNeeded();

        Vector3 localVelocity = transform.InverseTransformDirection(body.linearVelocity);
        Vector3 localAngularVelocity = transform.InverseTransformDirection(body.angularVelocity);

        float selfNormHp = health != null ? health.NormalizedHealth : 1f;
        float droughtRatio = Mathf.Clamp01((Time.fixedTime - lastDamageDealtTime) / CombatDroughtMaxTime);

        // 1-4. Cinematica locale del veicolo.
        sensor.AddObservation(Mathf.Clamp(localVelocity.x / ReferenceSpeed, -1f, 1f));
        sensor.AddObservation(Mathf.Clamp(localVelocity.z / ReferenceSpeed, -1f, 1f));
        sensor.AddObservation(Mathf.Clamp(localVelocity.y / ReferenceSpeed, -1f, 1f));
        sensor.AddObservation(Mathf.Clamp(localAngularVelocity.y / ReferenceAngularSpeed, -1f, 1f));

        // 5-12. Stato controlli, salute, drift, terreno, personalità, urgenza e orbita.
        sensor.AddObservation(lastThrottle);
        sensor.AddObservation(lastSteer);
        sensor.AddObservation(selfNormHp);
        sensor.AddObservation(car.IsDrifting ? 1f : 0f);
        sensor.AddObservation(car.IsGrounded ? 1f : 0f);
        sensor.AddObservation(aggressionProfile);
        sensor.AddObservation(droughtRatio);
        sensor.AddObservation(orbitAccumulator);

        // 13-42. Radar sui 3 avversari vivi più vicini (10 feature x 3 = 30).
        for (int i = 0; i < MaxRadarTargets; i++)
        {
            RadarTargetSlot slot = radarTargets[i];
            if (IsValidOpponent(slot.Health))
            {
                Vector3 toTarget = slot.Health.transform.position - transform.position;
                float distance = toTarget.magnitude;
                Vector3 localDir = distance > 0.001f
                    ? transform.InverseTransformDirection(toTarget / distance)
                    : Vector3.zero;

                Vector3 targetVel = slot.Body != null ? slot.Body.linearVelocity : Vector3.zero;
                Vector3 localRelVel = transform.InverseTransformDirection(targetVel - body.linearVelocity);
                Vector3 localTargetForward = transform.InverseTransformDirection(slot.Health.transform.forward);

                sensor.AddObservation(localDir.x);
                sensor.AddObservation(localDir.y);
                sensor.AddObservation(localDir.z);
                sensor.AddObservation(Mathf.Clamp01(distance / RadarReferenceDistance));
                sensor.AddObservation(slot.Health.NormalizedHealth);
                sensor.AddObservation(Mathf.Clamp(localRelVel.x / ReferenceSpeed, -1f, 1f));
                sensor.AddObservation(Mathf.Clamp(localRelVel.z / ReferenceSpeed, -1f, 1f));
                sensor.AddObservation(localTargetForward.x);
                sensor.AddObservation(localTargetForward.z);
                sensor.AddObservation(slot.HasLOS ? 1f : 0f);
            }
            else
            {
                sensor.AddObservation(0f);
                sensor.AddObservation(0f);
                sensor.AddObservation(0f);
                sensor.AddObservation(1f);
                sensor.AddObservation(0f);
                sensor.AddObservation(0f);
                sensor.AddObservation(0f);
                sensor.AddObservation(0f);
                sensor.AddObservation(0f);
                sensor.AddObservation(0f);
            }
        }
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        if (health != null && health.IsDead)
        {
            car.SetInputs(0f, 0f, false);
            return;
        }

        float throttle = Mathf.Clamp(actions.ContinuousActions[0], -1f, 1f);
        float steer = Mathf.Clamp(actions.ContinuousActions[1], -1f, 1f);
        bool drift = actions.DiscreteActions.Length > 0 && actions.DiscreteActions[0] == 1;

        RefreshRadarIfNeeded();
        UpdateOrbitAccumulator();

        EvaluateDrivingStability(throttle, steer);
        EvaluateMotionTimeAndOrbit();
        EvaluateTacticalPursuitAndDrift(steer);
        EvaluateProgress();

        lastThrottle = throttle;
        lastSteer = steer;

        car.SetInputs(throttle, steer, drift);

        if (debugDriving && Time.time >= nextDebugTime)
        {
            nextDebugTime = Time.time + 0.25f;
            float planarSpeed = GetPlanarSpeed();
            float drought = Time.fixedTime - lastDamageDealtTime;
            Debug.Log(
                $"[{name}] Agg:{aggressionProfile:F2} | HP:{(health != null ? health.CurrentHealth : 250f):F0} | " +
                $"Vel:{planarSpeed:F1} | Drift:{car.IsDrifting} | Orbit:{orbitAccumulator:F2} | Drought:{drought:F1}s"
            );
        }
    }

    private float SampleTrainingStartingHealth()
    {
        float maxHp = health != null ? health.MaxHealth : 250f;
        float roll = Random.value;

        if (roll < 0.40f)
            return maxHp;

        if (roll < 0.75f)
            return Random.Range(maxHp * 0.40f, maxHp * 0.88f);

        return Random.Range(maxHp * 0.14f, maxHp * 0.38f);
    }

    private float AssignMatchAggressionProfile()
    {
        if (health != null && health.PlayerNumber > 0)
        {
            float[] profiles = { 0.85f, -0.65f, 0.40f, -0.25f, 0.95f, -0.50f, 0.15f, 0.65f };
            return profiles[(health.PlayerNumber - 1) % profiles.Length];
        }

        return Random.Range(-0.75f, 0.90f);
    }

    private float GetDefensiveHealthThreshold()
    {
        return Mathf.Clamp(
            BaseDefensiveHealthThreshold - aggressionProfile * DefensiveThresholdAggressionShift,
            0.20f,
            0.48f);
    }

    private void ClearRadarSlots()
    {
        for (int i = 0; i < MaxRadarTargets; i++)
            radarTargets[i] = default;
    }

    private void RefreshRadarIfNeeded()
    {
        bool primaryInvalid = radarTargets[0].Health != null && !IsValidOpponent(radarTargets[0].Health);
        if (!primaryInvalid && Time.fixedTime < nextTargetScanTime)
            return;

        nextTargetScanTime = Time.fixedTime + TargetScanInterval;
        ScanNearestOpponents();
    }

    private void ScanNearestOpponents()
    {
        for (int i = 0; i < MaxRadarTargets; i++)
        {
            radarTargets[i] = new RadarTargetSlot { Distance = float.PositiveInfinity };
        }

        Vector3 myPos = transform.position;
        Vector3 rayOrigin = myPos + Vector3.up * LineOfSightVerticalOffset;

        if (arenaCars != null && arenaCars.Length > 1)
        {
            for (int i = 0; i < arenaCars.Length; i++)
                InsertCandidateIntoRadar(arenaCars[i], myPos);
        }
        else
        {
            var allCars = BumperCarHealth.AllCars;
            for (int i = 0; i < allCars.Count; i++)
                InsertCandidateIntoRadar(allCars[i], myPos);
        }

        for (int i = 0; i < MaxRadarTargets; i++)
        {
            BumperCarHealth candidate = radarTargets[i].Health;
            if (candidate == null)
                continue;

            radarTargets[i].Body = candidate.GetComponent<Rigidbody>();
            radarTargets[i].HasLOS = HasClearLineOfSight(
                rayOrigin,
                candidate.transform.position + Vector3.up * LineOfSightVerticalOffset);
        }
    }

    private void InsertCandidateIntoRadar(BumperCarHealth candidate, Vector3 myPos)
    {
        if (!IsValidOpponent(candidate))
            return;

        float dist = Vector3.Distance(myPos, candidate.transform.position);
        if (dist >= radarTargets[MaxRadarTargets - 1].Distance)
            return;

        int insertIndex = MaxRadarTargets - 1;
        while (insertIndex > 0 && dist < radarTargets[insertIndex - 1].Distance)
        {
            radarTargets[insertIndex] = radarTargets[insertIndex - 1];
            insertIndex--;
        }

        radarTargets[insertIndex] = new RadarTargetSlot
        {
            Health = candidate,
            Distance = dist
        };
    }

    private bool HasClearLineOfSight(Vector3 origin, Vector3 targetPoint)
    {
        if (obstacleLayerMask != 0)
            return !Physics.Linecast(origin, targetPoint, obstacleLayerMask, QueryTriggerInteraction.Ignore);

        if (Physics.Linecast(origin, targetPoint, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore))
            return !hit.collider.CompareTag("Obstacle");

        return true;
    }

    private bool IsValidOpponent(BumperCarHealth candidate)
    {
        return candidate != null &&
               candidate != health &&
               candidate.isActiveAndEnabled &&
               !candidate.IsDead;
    }

    private void UpdateOrbitAccumulator()
    {
        Vector3 localAngularVelocity = transform.InverseTransformDirection(body.angularVelocity);
        float dt = Time.fixedDeltaTime;

        orbitNetRadians = orbitNetRadians * Mathf.Exp(-OrbitDecayRate * dt) + localAngularVelocity.y * dt;
        orbitNetRadians = Mathf.Clamp(orbitNetRadians, -OrbitNormalizationRadians * 1.5f, OrbitNormalizationRadians * 1.5f);
        orbitAccumulator = Mathf.Clamp(orbitNetRadians / OrbitNormalizationRadians, -1f, 1f);
    }

    private void HandleDamageTaken(float damageAmount, bool causedDeath)
    {
        float maxHp = health != null ? health.MaxHealth : 250f;
        float damageRatio = damageAmount / maxHp;
        float cautionMultiplier = 1f - aggressionProfile * AggressionRewardModulation;

        float selfNormHp = health != null ? health.NormalizedHealth : 1f;
        float lowHpMultiplier = selfNormHp < GetDefensiveHealthThreshold()
            ? LowSelfHealthDamageTakenMultiplier
            : 1.0f;

        AddReward(-damageRatio * BaseFullHealthDamageTakenPenalty * cautionMultiplier * lowHpMultiplier);

        if (causedDeath)
        {
            AddReward(-BaseDeathPenalty * cautionMultiplier);

            if (EndEpisodeOnDeathInTraining && Academy.Instance.IsCommunicatorOn)
            {
                EndEpisode();
            }
        }
    }

    private void HandleDamageDealtDetailed(
        BumperCarHealth victim,
        float damageAmount,
        float victimPreviousNormalizedHealth,
        bool causedKill,
        bool wasCleanHit)
    {
        lastDamageDealtTime = Time.fixedTime;
        orbitNetRadians *= 0.25f;
        orbitAccumulator *= 0.25f;

        float maxHp = health != null ? health.MaxHealth : 250f;
        float damageRatio = damageAmount / maxHp;
        float offenseMultiplier = 1f + aggressionProfile * AggressionRewardModulation;

        float selfNormHp = health != null ? health.NormalizedHealth : 1f;
        float cleanMultiplier = wasCleanHit ? CleanFlankHitBonusMultiplier : 1.0f;
        float clutchFlankMultiplier = (wasCleanHit && selfNormHp < GetDefensiveHealthThreshold())
            ? LowSelfHealthCleanHitBonusMultiplier
            : 1.0f;
        float woundedMultiplier = victimPreviousNormalizedHealth < WoundedTargetHealthThreshold
            ? WoundedTargetHitBonusMultiplier
            : 1.0f;

        AddReward(
            damageRatio *
            BaseFullHealthDamageDealtReward *
            offenseMultiplier *
            cleanMultiplier *
            clutchFlankMultiplier *
            woundedMultiplier);

        if (causedKill)
        {
            AddReward(BaseKillReward * offenseMultiplier);
        }
    }

    private void EvaluateMotionTimeAndOrbit()
    {
        float selfNormHp = health != null ? health.NormalizedHealth : 1f;
        bool isDefensiveLowHp = selfNormHp < GetDefensiveHealthThreshold();
        float droughtDuration = Time.fixedTime - lastDamageDealtTime;

        float timePenaltyMultiplier = 1f;
        if (droughtDuration > CombatDroughtGraceTime)
        {
            float t = Mathf.Clamp01((droughtDuration - CombatDroughtGraceTime) / (CombatDroughtMaxTime - CombatDroughtGraceTime));
            float maxMult = isDefensiveLowHp ? LowHpCombatDroughtMaxMultiplier : CombatDroughtMaxMultiplier;
            timePenaltyMultiplier = Mathf.Lerp(1f, maxMult, t);
        }

        AddReward(-BaseTimePenalty * timePenaltyMultiplier);

        float absOrbit = Mathf.Abs(orbitAccumulator);
        if (droughtDuration > OrbitPenaltyGraceTime && absOrbit > OrbitPenaltyThreshold)
        {
            float excess = (absOrbit - OrbitPenaltyThreshold) / (1f - OrbitPenaltyThreshold);
            float orbitScale = isDefensiveLowHp ? 0.5f : 1.0f;
            AddReward(-OrbitMaxPenalty * excess * orbitScale);
        }

        float planarSpeed = GetPlanarSpeed();
        if (planarSpeed < MinActivePlanarSpeed)
        {
            float slowRatio = 1f - (planarSpeed / MinActivePlanarSpeed);
            AddReward(-LowSpeedMaxPenalty * slowRatio);
        }

        float forwardSpeed = Vector3.Dot(body.linearVelocity, transform.forward);
        if (forwardSpeed < -0.5f)
        {
            AddReward(-ReversePenalty);
        }

        if (planarSpeed < GeneralStuckSpeedThreshold)
        {
            generalStuckDuration += Time.fixedDeltaTime;
            if (generalStuckDuration >= MaxGeneralStuckTime && Academy.Instance.IsCommunicatorOn)
            {
                generalStuckDuration = 0f;
                AddReward(-GeneralStuckPenalty);
                EndEpisode();
            }
        }
        else
        {
            generalStuckDuration = 0f;
        }
    }

    private void EvaluateTacticalPursuitAndDrift(float steer)
    {
        float selfNormHp = health != null ? health.NormalizedHealth : 1f;
        bool isDefensiveLowHp = selfNormHp < GetDefensiveHealthThreshold();

        RadarTargetSlot prioritySlot = SelectPriorityHuntTarget(isDefensiveLowHp);
        if (!IsValidOpponent(prioritySlot.Health))
        {
            lastShapedTarget = null;
            return;
        }

        Vector3 toTarget = prioritySlot.Health.transform.position - transform.position;
        float distance = toTarget.magnitude;
        float planarSpeed = GetPlanarSpeed();

        if (lastShapedTarget == prioritySlot.Health)
        {
            float distDelta = Mathf.Clamp(lastShapedDistance - distance, -MaxDistanceDeltaPerStep, MaxDistanceDeltaPerStep);
            if (distDelta > 0f && planarSpeed >= MinSpeedForApproachBonus)
            {
                AddReward(distDelta * ApproachRewardPerMeter);
            }
            else if (distDelta < 0f)
            {
                AddReward(distDelta * ApproachRewardPerMeter);
            }
        }

        lastShapedTarget = prioritySlot.Health;
        lastShapedDistance = distance;

        if (car.IsDrifting && prioritySlot.HasLOS && planarSpeed >= MinSpeedForDriftBonus && distance > 0.5f)
        {
            Vector3 localDir = transform.InverseTransformDirection(toTarget / distance);
            if (localDir.z < 0.65f && steer * localDir.x > 0.25f)
            {
                AddReward(DriftTurnBonus);
            }
        }
    }

    private RadarTargetSlot SelectPriorityHuntTarget(bool isDefensiveLowHp)
    {
        RadarTargetSlot best = default;
        float bestScore = float.PositiveInfinity;
        Vector3 myPos = transform.position;

        for (int i = 0; i < MaxRadarTargets; i++)
        {
            RadarTargetSlot slot = radarTargets[i];
            if (!IsValidOpponent(slot.Health))
                continue;

            bool sameFloor = Mathf.Abs(slot.Health.transform.position.y - myPos.y) <= SameFloorMaxHeightDiff;
            bool exposedFlank = IsExposedFlank(slot, myPos);

            // In svantaggio di vita evita solo i frontali contro nemici sani;
            // se il nemico è critico O mostra fianco/retro sullo stesso piano entro 28m, resta un bersaglio valido.
            if (isDefensiveLowHp)
            {
                bool isCritical = slot.Health.NormalizedHealth <= CriticalTargetHealthThreshold;
                bool isGoodOpportunisticHit = sameFloor && slot.Distance <= OpportunisticFlankMaxDistance && exposedFlank;

                if (!isCritical && !isGoodOpportunisticHit)
                    continue;
            }

            float score = slot.Distance
                - (1f - slot.Health.NormalizedHealth) * 14f
                - (exposedFlank ? ExposedFlankBonusMeters : 0f)
                + (sameFloor ? 0f : 12f);

            if (score < bestScore)
            {
                bestScore = score;
                best = slot;
            }
        }

        return best;
    }

    private static bool IsExposedFlank(RadarTargetSlot slot, Vector3 myPos)
    {
        Vector3 targetToMe = myPos - slot.Health.transform.position;
        if (targetToMe.sqrMagnitude < 0.0001f)
            return false;

        float targetNoseTowardMe = Vector3.Dot(slot.Health.transform.forward, targetToMe.normalized);
        return targetNoseTowardMe < OpportunisticFlankMaxTargetNoseDot;
    }

    private void EvaluateDrivingStability(float throttle, float steer)
    {
        float throttleChange = Mathf.Abs(throttle - lastThrottle);
        AddReward(-ThrottleChangePenalty * throttleChange);

        float steerChange = steer - lastSteer;
        AddReward(-SteerChangePenalty * steerChange * steerChange);

        bool reversedDirection =
            Mathf.Abs(throttle) > DirectionSwitchThreshold &&
            Mathf.Abs(lastThrottle) > DirectionSwitchThreshold &&
            Mathf.Sign(throttle) != Mathf.Sign(lastThrottle);

        if (reversedDirection)
        {
            AddReward(-DirectionSwitchPenalty);
        }
    }

    private void EvaluateProgress()
    {
        if (Time.fixedTime < nextProgressCheckTime)
            return;

        nextProgressCheckTime = Time.fixedTime + ProgressCheckInterval;

        Vector3 displacement = transform.position - lastProgressPosition;
        displacement.y = 0f;

        if (displacement.magnitude < MinimumProgressDistance)
        {
            AddReward(-LowProgressPenalty);
        }

        lastProgressPosition = transform.position;
    }

    private float GetPlanarSpeed()
    {
        Vector3 v = body.linearVelocity;
        return Mathf.Sqrt(v.x * v.x + v.z * v.z);
    }

    private void HandleObstacleHit()
    {
        if (Time.fixedTime - lastObstacleHitTime < ObstacleHitCooldown)
            return;

        lastObstacleHitTime = Time.fixedTime;
        AddReward(-ObstacleCollisionPenalty);
    }

    private void HandleObstacleStay()
    {
        if (Time.fixedTime <= lastObstacleStayFixedTime)
            return;

        float elapsedSinceLastStay = Time.fixedTime - lastObstacleStayFixedTime;
        if (elapsedSinceLastStay <= Time.fixedDeltaTime * 2.5f)
        {
            obstacleStuckDuration += Time.fixedDeltaTime;
        }
        else
        {
            obstacleStuckDuration = Time.fixedDeltaTime;
        }

        lastObstacleStayFixedTime = Time.fixedTime;
        AddReward(-ObstacleStayPenalty);

        if (obstacleStuckDuration >= MaxObstacleStuckTime && Academy.Instance.IsCommunicatorOn)
        {
            obstacleStuckDuration = 0f;
            AddReward(-ObstacleStuckPenalty);
            EndEpisode();
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (collision.collider.CompareTag("Obstacle"))
            HandleObstacleHit();
    }

    private void OnCollisionStay(Collision collision)
    {
        if (collision.collider.CompareTag("Obstacle"))
            HandleObstacleStay();
    }

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Obstacle"))
            HandleObstacleHit();
    }

    private void OnTriggerStay(Collider other)
    {
        if (other.CompareTag("Obstacle"))
            HandleObstacleStay();
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var continuous = actionsOut.ContinuousActions;
        var discrete = actionsOut.DiscreteActions;

        continuous[0] = 0f;
        continuous[1] = 0f;

        if (discrete.Length > 0)
            discrete[0] = 0;

        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
            return;

        bool forward = keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed;
        bool backward = keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed;
        bool left = keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed;
        bool right = keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed;
        bool drift = keyboard.spaceKey.isPressed || keyboard.leftShiftKey.isPressed;

        continuous[0] = (forward ? 1f : 0f) - (backward ? 1f : 0f);
        continuous[1] = (right ? 1f : 0f) - (left ? 1f : 0f);

        if (discrete.Length > 0)
            discrete[0] = drift ? 1 : 0;
    }
}