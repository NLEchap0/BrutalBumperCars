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

    // Normalizzazione osservazioni & Radar tattico
    private const float ReferenceSpeed = 24f;
    private const float ReferenceAngularSpeed = 4f;
    private const float RadarReferenceDistance = 60f;
    private const float TargetScanInterval = 0.1f;
    private const float SameFloorMaxHeightDiff = 2.5f;
    private const float NoLineOfSightScorePenalty = 12f;
    private const float DifferentFloorScorePenalty = 18f;
    private const float LowHealthTargetBonusMeters = 6f;
    private const float LineOfSightVerticalOffset = 0.5f;

    // Gestione episodi e spawn (Training)
    private const int MaxEpisodeSteps = 1500; // 30s a 50 Hz con Take Actions Between Decisions attivo
    private const bool RandomizeSpawnYawInTraining = true;
    private const bool EndEpisodeOnDeathInTraining = true;

    // Pressione temporale & movimento minimo (zero farming da girotondo)
    private const float TimePenalty = 0.0012f; // -1.80 in 30s se gira a vuoto senza colpire
    private const float MinActivePlanarSpeed = 6.0f;
    private const float LowSpeedMaxPenalty = 0.003f;
    private const float ReversePenalty = 0.0015f;

    // Inseguimento potenziale anti-farming & Drift tattico
    private const float ApproachRewardPerMeter = 0.025f;
    private const float MaxDistanceDeltaPerStep = 1.0f;
    private const float MinSpeedForApproachBonus = 6.0f;
    private const float DriftTurnBonus = 0.0012f;
    private const float MinSpeedForDriftBonus = 10.0f;

    // Penalità - Collisioni & Anti-Incastro
    private const float ObstacleCollisionPenalty = 0.06f;
    private const float ObstacleHitCooldown = 0.5f;
    private const float ObstacleStayPenalty = 0.004f;
    private const float MaxObstacleStuckTime = 2.5f;
    private const float ObstacleStuckPenalty = 1.0f;
    private const float GeneralStuckSpeedThreshold = 2.0f;
    private const float MaxGeneralStuckTime = 4.0f;
    private const float GeneralStuckPenalty = 1.0f;

    // Ricompense e Penalità - Combattimento (modulate da aggressionProfile [-1, +1])
    private const float BaseDamageDealtRewardPerHp = 0.04f;
    private const float BaseDamageTakenPenaltyPerHp = 0.02f;
    private const float BaseKillReward = 3.5f;
    private const float BaseDeathPenalty = 2.5f;
    private const float AggressionRewardModulation = 0.25f;

    // Stabilità della guida
    private const float ThrottleChangePenalty = 0.0008f;
    private const float DirectionSwitchPenalty = 0.008f;
    private const float DirectionSwitchThreshold = 0.25f;

    // Controllo avanzamento
    private const float ProgressCheckInterval = 1.0f;
    private const float MinimumProgressDistance = 3.0f;
    private const float LowProgressPenalty = 0.05f;

    #endregion

    [Header("Debug guida")]
    [SerializeField] private bool debugDriving = false;

    private BumperCarController car;
    private BumperCarHealth health;
    private Rigidbody body;
    private BumperCarHealth[] arenaCars;
    private int obstacleLayerMask;

    private Vector3 initialPosition;
    private Quaternion initialRotation;

    // Profilo personalità [-1 = opportunista/flanker, +1 = cacciatore berserker]
    private float aggressionProfile;

    private float lastThrottle;
    private float lastSteer;

    // Caching bersaglio tattico & shaping potenziale
    private BumperCarHealth currentTarget;
    private Rigidbody currentTargetBody;
    private bool currentTargetHasLOS;
    private float nextTargetScanTime;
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
            health.OnDamageDealt += HandleDamageDealt;
        }

        // In partita reale assegna profili di personalità differenziati per ogni bot.
        aggressionProfile = AssignMatchAggressionProfile();

        MaxStep = Academy.Instance.IsCommunicatorOn ? MaxEpisodeSteps : 0;
    }

    private void OnDestroy()
    {
        if (health != null)
        {
            health.OnDamageTaken -= HandleDamageTaken;
            health.OnDamageDealt -= HandleDamageDealt;
        }
    }

    public override void OnEpisodeBegin()
    {
        lastThrottle = 0f;
        lastSteer = 0f;

        currentTarget = null;
        currentTargetBody = null;
        currentTargetHasLOS = false;
        nextTargetScanTime = float.NegativeInfinity;
        lastShapedTarget = null;
        lastShapedDistance = 0f;

        lastObstacleHitTime = float.NegativeInfinity;
        lastObstacleStayFixedTime = float.NegativeInfinity;
        obstacleStuckDuration = 0f;
        generalStuckDuration = 0f;

        Quaternion spawnRotation = initialRotation;
        if (Academy.Instance.IsCommunicatorOn)
        {
            if (RandomizeSpawnYawInTraining)
                spawnRotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);

            aggressionProfile = Random.Range(-1f, 1f);
        }

        car.ResetForEpisode(initialPosition, spawnRotation);

        if (health != null)
        {
            health.ResetForEpisode();
        }

        lastProgressPosition = initialPosition;
        nextProgressCheckTime = Time.fixedTime + ProgressCheckInterval;
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        RefreshTargetIfNeeded();

        Vector3 localVelocity = transform.InverseTransformDirection(body.linearVelocity);
        Vector3 localAngularVelocity = transform.InverseTransformDirection(body.angularVelocity);

        // 1-4. Cinematica locale del veicolo.
        sensor.AddObservation(Mathf.Clamp(localVelocity.x / ReferenceSpeed, -1f, 1f));
        sensor.AddObservation(Mathf.Clamp(localVelocity.z / ReferenceSpeed, -1f, 1f));
        sensor.AddObservation(Mathf.Clamp(localVelocity.y / ReferenceSpeed, -1f, 1f));
        sensor.AddObservation(Mathf.Clamp(localAngularVelocity.y / ReferenceAngularSpeed, -1f, 1f));

        // 5-10. Stato controlli, salute, drift, terreno e personalità.
        sensor.AddObservation(lastThrottle);
        sensor.AddObservation(lastSteer);
        sensor.AddObservation(health != null ? health.NormalizedHealth : 1f);
        sensor.AddObservation(car.IsDrifting ? 1f : 0f);
        sensor.AddObservation(car.IsGrounded ? 1f : 0f);
        sensor.AddObservation(aggressionProfile);

        // 11-20. Radar tattico sul miglior bersaglio (dir 3D, dist, HP, vel. relativa, orientamento, LOS).
        if (IsValidOpponent(currentTarget))
        {
            Vector3 toTarget = currentTarget.transform.position - transform.position;
            float distance = toTarget.magnitude;
            Vector3 localDir = distance > 0.001f
                ? transform.InverseTransformDirection(toTarget / distance)
                : Vector3.zero;

            Vector3 targetVel = currentTargetBody != null ? currentTargetBody.linearVelocity : Vector3.zero;
            Vector3 localRelVel = transform.InverseTransformDirection(targetVel - body.linearVelocity);
            Vector3 localTargetForward = transform.InverseTransformDirection(currentTarget.transform.forward);

            sensor.AddObservation(localDir.x);
            sensor.AddObservation(localDir.y);
            sensor.AddObservation(localDir.z);
            sensor.AddObservation(Mathf.Clamp01(distance / RadarReferenceDistance));
            sensor.AddObservation(currentTarget.NormalizedHealth);
            sensor.AddObservation(Mathf.Clamp(localRelVel.x / ReferenceSpeed, -1f, 1f));
            sensor.AddObservation(Mathf.Clamp(localRelVel.z / ReferenceSpeed, -1f, 1f));
            sensor.AddObservation(localTargetForward.x);
            sensor.AddObservation(localTargetForward.z);
            sensor.AddObservation(currentTargetHasLOS ? 1f : 0f);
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

        RefreshTargetIfNeeded();

        EvaluateDrivingStability(throttle);
        EvaluateMotionAndTime();
        EvaluateApproachAndDrift(steer);
        EvaluateProgress();

        lastThrottle = throttle;
        lastSteer = steer;

        car.SetInputs(throttle, steer, drift);

        if (debugDriving && Time.time >= nextDebugTime)
        {
            nextDebugTime = Time.time + 0.25f;
            float planarSpeed = GetPlanarSpeed();
            Debug.Log(
                $"[{name}] Agg:{aggressionProfile:F2} | Thr:{throttle:F2} Str:{steer:F2} | " +
                $"Drift:{drift} (Act:{car.IsDrifting}) | Vel:{planarSpeed:F1} m/s | " +
                $"LOS:{currentTargetHasLOS} | HP:{(health != null ? health.CurrentHealth : 100f):F0}"
            );
        }
    }

    private float AssignMatchAggressionProfile()
    {
        if (health != null && health.PlayerNumber > 0)
        {
            // Distribuisce personalità diverse in modo deterministico tra i bot in partita.
            float[] profiles = { 0.85f, -0.75f, 0.35f, -0.30f, 0.95f, -0.55f, 0.10f, 0.60f };
            return profiles[(health.PlayerNumber - 1) % profiles.Length];
        }

        return Random.Range(-0.85f, 0.85f);
    }

    private void RefreshTargetIfNeeded()
    {
        bool targetInvalid = !IsValidOpponent(currentTarget);
        if (!targetInvalid && Time.fixedTime < nextTargetScanTime)
            return;

        nextTargetScanTime = Time.fixedTime + TargetScanInterval;
        SelectBestTarget();
    }

    private void SelectBestTarget()
    {
        BumperCarHealth bestCandidate = null;
        bool bestHasLOS = false;
        float bestScore = float.PositiveInfinity;

        Vector3 myPos = transform.position;
        Vector3 rayOrigin = myPos + Vector3.up * LineOfSightVerticalOffset;

        if (arenaCars != null && arenaCars.Length > 1)
        {
            for (int i = 0; i < arenaCars.Length; i++)
            {
                EvaluateTargetCandidate(arenaCars[i], myPos, rayOrigin, ref bestCandidate, ref bestHasLOS, ref bestScore);
            }
        }
        else
        {
            var allCars = BumperCarHealth.AllCars;
            for (int i = 0; i < allCars.Count; i++)
            {
                EvaluateTargetCandidate(allCars[i], myPos, rayOrigin, ref bestCandidate, ref bestHasLOS, ref bestScore);
            }
        }

        currentTarget = bestCandidate;
        currentTargetBody = bestCandidate != null ? bestCandidate.GetComponent<Rigidbody>() : null;
        currentTargetHasLOS = bestHasLOS;
    }

    private void EvaluateTargetCandidate(
        BumperCarHealth candidate,
        Vector3 myPos,
        Vector3 rayOrigin,
        ref BumperCarHealth bestCandidate,
        ref bool bestHasLOS,
        ref float bestScore)
    {
        if (!IsValidOpponent(candidate))
            return;

        Vector3 candidatePos = candidate.transform.position;
        float distance = Vector3.Distance(myPos, candidatePos);
        bool sameFloor = Mathf.Abs(candidatePos.y - myPos.y) <= SameFloorMaxHeightDiff;
        bool hasLOS = HasClearLineOfSight(rayOrigin, candidatePos + Vector3.up * LineOfSightVerticalOffset);

        float score = distance
            + (hasLOS ? 0f : NoLineOfSightScorePenalty)
            + (sameFloor ? 0f : DifferentFloorScorePenalty)
            - (1f - candidate.NormalizedHealth) * LowHealthTargetBonusMeters;

        if (score < bestScore)
        {
            bestScore = score;
            bestCandidate = candidate;
            bestHasLOS = hasLOS;
        }
    }

    private bool HasClearLineOfSight(Vector3 origin, Vector3 targetPoint)
    {
        if (obstacleLayerMask != 0)
        {
            return !Physics.Linecast(origin, targetPoint, obstacleLayerMask, QueryTriggerInteraction.Ignore);
        }

        if (Physics.Linecast(origin, targetPoint, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore))
        {
            return !hit.collider.CompareTag("Obstacle");
        }

        return true;
    }

    private bool IsValidOpponent(BumperCarHealth candidate)
    {
        return candidate != null &&
               candidate != health &&
               candidate.isActiveAndEnabled &&
               !candidate.IsDead;
    }

    private void HandleDamageTaken(float damageAmount, bool causedDeath)
    {
        float cautionMultiplier = 1f - aggressionProfile * AggressionRewardModulation;
        AddReward(-damageAmount * BaseDamageTakenPenaltyPerHp * cautionMultiplier);

        if (causedDeath)
        {
            AddReward(-BaseDeathPenalty * cautionMultiplier);

            if (EndEpisodeOnDeathInTraining && Academy.Instance.IsCommunicatorOn)
            {
                EndEpisode();
            }
        }
    }

    private void HandleDamageDealt(float damageAmount, bool causedKill)
    {
        float offenseMultiplier = 1f + aggressionProfile * AggressionRewardModulation;
        AddReward(damageAmount * BaseDamageDealtRewardPerHp * offenseMultiplier);

        if (causedKill)
        {
            AddReward(BaseKillReward * offenseMultiplier);
        }
    }

    private void EvaluateMotionAndTime()
    {
        AddReward(-TimePenalty);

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

        // Anti-incastro generale (anche stallo auto-contro-auto lontano dai muri).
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

    private void EvaluateApproachAndDrift(float steer)
    {
        if (!IsValidOpponent(currentTarget))
        {
            lastShapedTarget = null;
            return;
        }

        Vector3 toTarget = currentTarget.transform.position - transform.position;
        float distance = toTarget.magnitude;
        float planarSpeed = GetPlanarSpeed();

        // Shaping potenziale simmetrico: premia avvicinarsi in LOS e sottrae se si allontana (impossibile da farmare).
        if (lastShapedTarget == currentTarget)
        {
            float distDelta = Mathf.Clamp(lastShapedDistance - distance, -MaxDistanceDeltaPerStep, MaxDistanceDeltaPerStep);
            if (currentTargetHasLOS)
            {
                if (distDelta > 0f && planarSpeed >= MinSpeedForApproachBonus)
                {
                    AddReward(distDelta * ApproachRewardPerMeter);
                }
                else if (distDelta < 0f)
                {
                    AddReward(distDelta * ApproachRewardPerMeter);
                }
            }
        }

        lastShapedTarget = currentTarget;
        lastShapedDistance = distance;

        // Neutralizza la TimePenalty durante un drift mirato verso un bersaglio laterale o alle spalle.
        if (car.IsDrifting && currentTargetHasLOS && planarSpeed >= MinSpeedForDriftBonus && distance > 0.5f)
        {
            Vector3 localDir = transform.InverseTransformDirection(toTarget / distance);
            if (localDir.z < 0.65f && steer * localDir.x > 0.25f)
            {
                AddReward(DriftTurnBonus);
            }
        }
    }

    private void EvaluateDrivingStability(float throttle)
    {
        float throttleChange = Mathf.Abs(throttle - lastThrottle);
        AddReward(-ThrottleChangePenalty * throttleChange);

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
        {
            HandleObstacleHit();
        }
    }

    private void OnCollisionStay(Collision collision)
    {
        if (collision.collider.CompareTag("Obstacle"))
        {
            HandleObstacleStay();
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Obstacle"))
        {
            HandleObstacleHit();
        }
    }

    private void OnTriggerStay(Collider other)
    {
        if (other.CompareTag("Obstacle"))
        {
            HandleObstacleStay();
        }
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

        bool forward =
            keyboard.wKey.isPressed ||
            keyboard.upArrowKey.isPressed;

        bool backward =
            keyboard.sKey.isPressed ||
            keyboard.downArrowKey.isPressed;

        bool left =
            keyboard.aKey.isPressed ||
            keyboard.leftArrowKey.isPressed;

        bool right =
            keyboard.dKey.isPressed ||
            keyboard.rightArrowKey.isPressed;

        bool drift =
            keyboard.spaceKey.isPressed ||
            keyboard.leftShiftKey.isPressed;

        continuous[0] =
            (forward ? 1f : 0f) -
            (backward ? 1f : 0f);

        continuous[1] =
            (right ? 1f : 0f) -
            (left ? 1f : 0f);

        if (discrete.Length > 0)
            discrete[0] = drift ? 1 : 0;
    }
}