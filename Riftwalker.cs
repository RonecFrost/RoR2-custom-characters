using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using BepInEx;
using R2API;
using R2API.ContentManagement;
using R2API.Networking;
using R2API.Networking.Interfaces;
using EntityStates;
using RoR2;
using RoR2.Skills;
using RoR2.Projectile;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Networking;

namespace RiftwalkerMod
{
    [BepInPlugin("com.ronecfrost.riftwalker", "Riftwalker", "0.1.5")]
    [BepInDependency(PrefabAPI.PluginGUID)]
    [BepInDependency(R2APIContentManager.PluginGUID)]
    [BepInDependency(LanguageAPI.PluginGUID)]
    [BepInDependency(NetworkingAPI.PluginGUID)]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static GameObject BodyPrefab;
        internal static GameObject ImpactEffect, SlashEffect, KnifeGhost, KnifeProjectile;
        internal static float KnifeSpeed = 110f;
        internal static bool KnifeGravity = true;
        internal static BepInEx.Logging.ManualLogSource Log;
        internal static float MercSwingDuration => ReadMercDuration("baseDurationBeforeInterruptable", .5f);
        private static float ReadMercDuration(string name, float fallback)
        {
            var t = typeof(EntityStates.Merc.Weapon.GroundLight2);
            var f = t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (f != null && f.GetValue(null) is float v && v > .05f) return v;
            return fallback;
        }
        private void Awake()
        {
            Log = Logger;
            NetworkingAPI.RegisterMessageType<AnchorSync>();
            NetworkingAPI.RegisterMessageType<WarpSync>();
            try
            {
                BuildSurvivor();
                Logger.LogInfo("Riftwalker v0.1.5 registered.");
            }
            catch (Exception ex) { Logger.LogError(ex); }
        }

        private static void BuildSurvivor()
        {
            var original = Addressables.LoadAssetAsync<GameObject>("RoR2/Base/Merc/MercBody.prefab").WaitForCompletion();
            var originalDef = Addressables.LoadAssetAsync<SurvivorDef>("RoR2/Base/Merc/Merc.asset").WaitForCompletion();
            if (!original || !originalDef) throw new InvalidOperationException("Mercenary assets unavailable");
            BodyPrefab = PrefabAPI.InstantiateClone(original, "RonecRiftwalkerBody", true);
            var body = BodyPrefab.GetComponent<CharacterBody>();
            body.baseNameToken = "RIFTWALKER_NAME";
            body.subtitleNameToken = "RIFTWALKER_SUBTITLE";
            body.baseMaxHealth = 110f; body.levelMaxHealth = 33f;
            body.baseRegen = 1f; body.levelRegen = .2f;
            body.baseDamage = 12f; body.levelDamage = 2.4f;
            body.baseMoveSpeed = 7f; body.baseArmor = 0f;
            body.baseAttackSpeed = 1f; body.baseCrit = 1f;
            body.baseJumpCount = 1;
            BodyPrefab.AddComponent<AnchorController>();
            Log.LogInfo("Riftwalker: body cloned; retaining stock Mercenary state machines.");

            LanguageAPI.Add("RIFTWALKER_NAME", "Riftwalker");
            LanguageAPI.Add("RIFTWALKER_SUBTITLE", "The Spatial Assassin");
            LanguageAPI.Add("RIFTWALKER_DESC", "Manipulate space to cut enemies at close to medium range. Throw kunais to establish warp anchors, then use them to reposition or tear enemies apart.");
            LanguageAPI.Add("RIFTWALKER_OUTRO", "..and so he left, space itself yielding.");
            LanguageAPI.Add("RIFTWALKER_PASSIVE", "Warp Sight");
            LanguageAPI.Add("RIFTWALKER_PASSIVE_DESC", "See your own kunai anchors through terrain. Aim near an anchor to select it.");
            var locator = BodyPrefab.GetComponent<SkillLocator>();
            locator.passiveSkill.enabled = true;
            locator.passiveSkill.skillNameToken = "RIFTWALKER_PASSIVE";
            locator.passiveSkill.skillDescriptionToken = "RIFTWALKER_PASSIVE_DESC";
            locator.passiveSkill.icon = SafeIcon("PASSIVE", locator.passiveSkill.icon);
            AddSkill(locator.primary, typeof(SlashState), "PRIMARY", "Rift Slash", "Agile. Cut space at your aim point for 150% damage within 20m.", 1, .1f, false, "Weapon");
            AddSkill(locator.secondary, typeof(ThrowState), "SECONDARY", "Warp Kunai", "Agile. Throw an anchor for 250% damage. Holds four charges. Older anchors are replaced at capacity.", 4, 4f, true, "Weapon");
            AddSkill(locator.utility, typeof(StepState), "UTILITY", "Rift Step", "Agile. Warp 15m toward your aim, or consume a selected anchor to warp to it. Strike attached enemies for 400% damage. Separate 4s and 0.5s cooldowns.", 1, 4f, true, "Weapon", true);
            AddSkill(locator.special, typeof(BlindState), "SPECIAL", "Blind Warp", "Rupture all embedded enemy anchors for 800% damage each. Terrain anchors are preserved.", 1, 16f, true, "Weapon");

            Log.LogInfo("Riftwalker: skill families ready.");
            var survivor = Instantiate(originalDef);
            ((ScriptableObject)survivor).name = "RonecRiftwalkerSurvivor";
            survivor.cachedName = "RonecRiftwalker";
            survivor.bodyPrefab = BodyPrefab;
            survivor.displayNameToken = "RIFTWALKER_NAME";
            survivor.descriptionToken = "RIFTWALKER_DESC";
            survivor.outroFlavorToken = "RIFTWALKER_OUTRO";
            survivor.unlockableDef = null;
            survivor.desiredSortPosition = 10000f;
            survivor.hidden = false;
            // Optional cosmetics must not prevent survivor registration.
            try
            {
                BodyPrefab.AddComponent<RiftPalette>();
                if (originalDef.displayPrefab)
                {
                    var display = PrefabAPI.InstantiateClone(originalDef.displayPrefab, "RiftwalkerDisplay", false);
                    display.AddComponent<RiftPalette>();
                    survivor.displayPrefab = display;
                }
            }
            catch (Exception e) { Log.LogWarning("Riftwalker cosmetic setup failed: " + e); }
            ContentAddition.AddBody(BodyPrefab);
            ContentAddition.AddSurvivorDef(survivor);
            Log.LogInfo("Riftwalker: body and survivor submitted to content catalog.");

            try
            {
                var knife = Addressables.LoadAssetAsync<GameObject>("RoR2/Base/Bandit2/Bandit2ShivProjectile.prefab").WaitForCompletion();
                if (!knife) throw new InvalidOperationException("Bandit shiv projectile missing");
                var pc = knife.GetComponent<ProjectileController>();
                if (pc)
                {
                    KnifeGhost = pc.ghostPrefab;
                    if (!KnifeGhost && pc.ghostPrefabAddress != null && pc.ghostPrefabAddress.RuntimeKeyIsValid())
                        KnifeGhost = pc.ghostPrefabAddress.LoadAssetAsync().WaitForCompletion();
                }
                KnifeProjectile = PrefabAPI.InstantiateClone(knife, "RiftwalkerNativeKunaiProjectile", true);
                var cloneController = KnifeProjectile.GetComponent<ProjectileController>();
                if (cloneController && KnifeGhost) cloneController.ghostPrefab = KnifeGhost;
                foreach (var component in KnifeProjectile.GetComponents<MonoBehaviour>())
                {
                    if (component is IProjectileImpactBehavior) UnityEngine.Object.DestroyImmediate(component);
                }
                KnifeProjectile.AddComponent<RiftKunaiImpact>();
                var simple = KnifeProjectile.GetComponent<ProjectileSimple>();
                if (simple) { simple.desiredForwardSpeed = KnifeSpeed; simple.lifetime = 4f; }
                var rb = KnifeProjectile.GetComponent<Rigidbody>();
                if (rb) KnifeGravity = rb.useGravity;
                ContentAddition.AddProjectile(KnifeProjectile);
                Log.LogInfo("Riftwalker native kunai registered; ghost=" + (KnifeGhost ? KnifeGhost.name : "missing") + ", speed=" + KnifeSpeed + ", gravity=" + KnifeGravity);
            }
            catch (Exception e) { KnifeProjectile = null; Log.LogError("Riftwalker kunai asset: " + e); }
            // Use a stock impact effect if available. The prototype requires no asset bundle.
            try { ImpactEffect = Addressables.LoadAssetAsync<GameObject>("RoR2/Base/Merc/OmniImpactVFXSlashMerc.prefab").WaitForCompletion(); }
            catch { ImpactEffect = null; }
            try { SlashEffect = Addressables.LoadAssetAsync<GameObject>("RoR2/Base/Merc/MercSwordSlash.prefab").WaitForCompletion(); }
            catch { SlashEffect = null; }
            // Stock muzzle effects are sometimes not registered as networked effects. Register a clone for world-space spawning.
            if (SlashEffect)
            {
                var clone = PrefabAPI.InstantiateClone(SlashEffect, "RiftwalkerWorldSlash", false);
                if (!clone.GetComponent<EffectComponent>()) clone.AddComponent<EffectComponent>();
                if (!clone.GetComponent<VFXAttributes>()) clone.AddComponent<VFXAttributes>();
                clone.AddComponent<DestroyOnTimer>().duration = 2f;
                ContentAddition.AddEffect(clone);
                SlashEffect = clone;
            }
        }

        private static Sprite SafeIcon(string key, Sprite fallback)
        {
            try
            {
                var icon = RiftIcons.Make(key);
                return icon ? icon : fallback;
            }
            catch (Exception e) { Log.LogWarning("Riftwalker icon " + key + ": " + e); return fallback; }
        }

        private static void AddSkill(GenericSkill slot, Type state, string key, string title, string desc, int stock, float cooldown, bool press, string machine, bool manual = false)
        {
            ContentAddition.AddEntityState(state, out _);
            string token = "RIFTWALKER_" + key;
            LanguageAPI.Add(token, title);
            LanguageAPI.Add(token + "_DESC", desc);
            var def = ScriptableObject.CreateInstance<SkillDef>();
            ((ScriptableObject)def).name = token; def.skillName = token; def.skillNameToken = token;
            def.skillDescriptionToken = token + "_DESC";
            def.icon = SafeIcon(key, slot.skillFamily.variants[0].skillDef.icon);
            def.activationState = new SerializableEntityStateType(state);
            // Reuse the original skill slot state machine instead of adding network components.
            def.activationStateMachineName = machine;
            Log.LogInfo("Riftwalker: " + title + " uses " + def.activationStateMachineName);
            def.baseMaxStock = stock; def.baseRechargeInterval = cooldown;
            def.beginSkillCooldownOnSkillEnd = false;
            def.cancelSprintingOnActivation = false; def.canceledFromSprinting = false;
            def.fullRestockOnAssign = true; def.isCombatSkill = true;
            def.mustKeyPress = press; def.rechargeStock = 1;
            def.requiredStock = manual ? 0 : 1; def.stockToConsume = manual ? 0 : 1;
            def.interruptPriority = key == "PRIMARY" ? InterruptPriority.Skill : InterruptPriority.PrioritySkill;
            ContentAddition.AddSkillDef(def);
            var family = ScriptableObject.CreateInstance<SkillFamily>();
            ((ScriptableObject)family).name = token + "_FAMILY";
            family.variants = new[] { new SkillFamily.Variant { skillDef = def } };
            ContentAddition.AddSkillFamily(family);
            typeof(GenericSkill).GetField("_skillFamily", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SetValue(slot, family);
        }
    }

    public abstract class RiftState : BaseSkillState
    {
        protected AnchorController Controller => characterBody ? characterBody.GetComponent<AnchorController>() : GetComponent<AnchorController>();
        protected abstract float Duration { get; }
        public override void FixedUpdate()
        {
            base.FixedUpdate();
            if (isAuthority && fixedAge >= Duration) outer.SetNextStateToMain();
        }
        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.PrioritySkill;
    }

    public sealed class SlashState : RiftState
    {
        protected override float Duration => Mathf.Max(.12f, Plugin.MercSwingDuration / Mathf.Max(.1f, attackSpeedStat));
        private bool fired;
        public override InterruptPriority GetMinimumInterruptPriority() => InterruptPriority.PrioritySkill;
        public override void OnEnter()
        {
            base.OnEnter();
            int swing = Controller ? Controller.NextSwing() : 1;
            PlayCrossfade("FullBody, Override", "GroundLight" + swing, "GroundLight.playbackRate", Duration, .05f);
            if (characterBody) characterBody.SetAimTimer(Duration + .1f);
        }
        public override void FixedUpdate()
        {
            if (!fired && fixedAge >= Duration * .12f)
            {
                fired = true;
                if (NetworkServer.active && Controller) Controller.Slash(GetAimRay());
            }
            base.FixedUpdate();
        }
    }
    public sealed class ThrowState : RiftState
    {
        protected override float Duration => .25f / Mathf.Max(.1f, attackSpeedStat);
        public override void OnEnter()
        {
            base.OnEnter();
            if (NetworkServer.active && Controller) Controller.Throw(GetAimRay());
            else if (NetworkServer.active) Plugin.Log.LogWarning("Warp Kunai: controller missing");

        }
    }
    public sealed class StepState : RiftState
    {
        protected override float Duration => .10f;
        public override void OnEnter()
        {
            base.OnEnter();
            if (NetworkServer.active && Controller) Controller.Step(GetAimRay());
            else if (NetworkServer.active) Plugin.Log.LogWarning("Rift Step: controller missing");
        }
    }
    public sealed class BlindState : RiftState
    {
        protected override float Duration => .35f / Mathf.Max(.1f, attackSpeedStat);
        public override void OnEnter()
        {
            base.OnEnter();
            if (NetworkServer.active && Controller) Controller.Blind();
            else if (NetworkServer.active) Plugin.Log.LogWarning("Blind Warp: controller missing");
        }
    }

    public sealed class AnchorController : MonoBehaviour
    {
        internal sealed class Anchor
        {
            public Vector3 Position, Direction, Velocity, Normal = Vector3.up, Offset;
            public CharacterBody Target;
            public float Distance;
            public bool Flying, WasAttached;
            public RiftKunaiImpact Projectile;
        }
        private readonly List<Anchor> anchors = new List<Anchor>();
        private CharacterBody body;
        private NetworkIdentity identity;
        private float stepTimer, anchorTimer, syncTimer, nextSlash;
        private float stepReadyAt, anchorReadyAt;
        private bool tickWarned, firstTick, syncWarned;
        private int stepCharges = 1;
        private int swingIndex;
        private readonly List<GameObject> visuals = new List<GameObject>();
        private static Mesh starMesh;
        private static Material starMaterial;
        public int NextSwing() { swingIndex = swingIndex % 2 + 1; return swingIndex; }
        private Vector3[] remotePositions = Array.Empty<Vector3>();
        private bool[] remoteFlying = Array.Empty<bool>();
        private float remoteStep, remoteAnchor;
        private int remoteCharges;
        private static int WorldMask => LayerIndex.world.mask;
        private static int HitMask => LayerIndex.world.mask | LayerIndex.entityPrecise.mask;
        private int Capacity => body && body.skillLocator && body.skillLocator.secondary ? Mathf.Max(1, body.skillLocator.secondary.maxStock) : 4;
        private void Awake()
        {
            body = GetComponent<CharacterBody>();
            identity = GetComponent<NetworkIdentity>();
        }

        private void Start()
        {
            if (!body) body = GetComponent<CharacterBody>();
            if (!identity) identity = GetComponent<NetworkIdentity>();
            if (NetworkServer.active) Plugin.Log.LogInfo("Riftwalker spawned: secondary stock " + body.skillLocator.secondary.stock + "/" + Capacity);
        }

        private bool Enemy(CharacterBody other)
        {
            return other && other != body && other.healthComponent && other.healthComponent.alive && other.teamComponent && body.teamComponent &&
                other.teamComponent.teamIndex != body.teamComponent.teamIndex;
        }

        private bool Trace(Vector3 origin, Vector3 direction, float distance, out RaycastHit hit, out CharacterBody target)
        {
            var hits = Physics.RaycastAll(origin, direction, distance, HitMask, QueryTriggerInteraction.Collide);
            Array.Sort(hits, (a,b) => a.distance.CompareTo(b.distance));
            foreach (var h in hits)
            {
                var hb = h.collider.GetComponent<HurtBox>();
                if (hb && hb.healthComponent)
                {
                    var candidate = hb.healthComponent.body;
                    if (Enemy(candidate)) { hit = h; target = candidate; return true; }
                    continue;
                }
                if (h.collider.gameObject.layer == LayerIndex.world.intVal)
                { hit = h; target = null; return true; }
            }
            hit = default; target = null; return false;
        }

        private void Damage(CharacterBody victim, float coefficient, Vector3 pos)
        {
            if (!Enemy(victim)) return;
            var info = new DamageInfo {
                attacker = gameObject, inflictor = gameObject,
                damage = body.damage * coefficient, position = pos,
                crit = Util.CheckRoll(body.crit, body.master), procCoefficient = 1f,
                force = Vector3.zero, damageColorIndex = DamageColorIndex.Default
            };
            victim.healthComponent.TakeDamage(info);
            GlobalEventManager.instance.OnHitEnemy(info, victim.gameObject);
            GlobalEventManager.instance.OnHitAll(info, victim.gameObject);
        }

        private void Impact(Vector3 pos)
        {
            try { if (Plugin.ImpactEffect) EffectManager.SpawnEffect(Plugin.ImpactEffect, new EffectData { origin = pos, scale = 2f }, true); } catch (Exception e) { Plugin.Log.LogWarning("Impact effect: " + e.Message); }
        }

        public void Slash(Ray ray)
        {
            if (Time.fixedTime < nextSlash) return;
            nextSlash = Time.fixedTime + Mathf.Max(.10f, Plugin.MercSwingDuration / Mathf.Max(.1f, body.attackSpeed) - Time.fixedDeltaTime);
            var pos = ray.GetPoint(20f);
            if (Trace(ray.origin, ray.direction, 20f, out var hit, out _)) pos = hit.point;
            var found = new HashSet<HealthComponent>();
            foreach (var collider in Physics.OverlapSphere(pos, 2f, LayerIndex.entityPrecise.mask, QueryTriggerInteraction.Collide))
            {
                var hb = collider.GetComponent<HurtBox>();
                if (!hb || !hb.healthComponent || !found.Add(hb.healthComponent)) continue;
                var target = hb.healthComponent.body;
                if (!Enemy(target)) continue;
                if (Physics.Linecast(ray.origin, ((Component)hb).transform.position, WorldMask, QueryTriggerInteraction.Ignore)) continue;
                Damage(target, 1.5f, ((Component)hb).transform.position);
            }
            try { if (Plugin.SlashEffect) EffectManager.SpawnEffect(Plugin.SlashEffect, new EffectData { origin = pos, rotation = Util.QuaternionSafeLookRotation(ray.direction), scale = 1.5f }, true); else Impact(pos); } catch (Exception e) { Plugin.Log.LogWarning("Slash VFX: " + e.Message); }
        }

        public void Throw(Ray ray)
        {
            Plugin.Log.LogInfo("Warp Kunai activation reached");
            if (!Plugin.KnifeProjectile)
            {
                Plugin.Log.LogError("Warp Kunai unavailable: native projectile registration failed");
                return;
            }
            Vector3 direction = ray.direction.sqrMagnitude > .01f ? ray.direction.normalized : ((Component)body).transform.forward;
            ProjectileManager.instance.FireProjectile(new FireProjectileInfo
            {
                projectilePrefab = Plugin.KnifeProjectile,
                position = ray.origin + direction * .45f,
                rotation = Util.QuaternionSafeLookRotation(direction),
                owner = gameObject,
                damage = body.damage * 2.5f,
                force = 0f,
                crit = Util.CheckRoll(body.crit, body.master),
                speedOverride = Plugin.KnifeSpeed
            });
            Plugin.Log.LogInfo("Warp Kunai: fired native projectile at " + Plugin.KnifeSpeed + "m/s");
        }

        internal void RegisterFlight(RiftKunaiImpact projectile)
        {
            if (anchors.Any(a => a.Projectile == projectile)) return;
            while (anchors.Count >= Capacity) RemoveAnchor(0);
            anchors.Add(new Anchor { Position = projectile.transform.position, Flying = true, Projectile = projectile });
        }

        private void RemoveAnchor(int index)
        {
            var a = anchors[index];
            anchors.RemoveAt(index);
            if (a.Projectile) NetworkServer.Destroy(a.Projectile.gameObject);
        }

        internal void Land(RiftKunaiImpact projectile, Vector3 pos, Vector3 normal, CharacterBody target)
        {
            RegisterFlight(projectile);
            var a = anchors.Find(x => x.Projectile == projectile);
            if (a == null) return;
            a.Projectile = null;
            a.Position = pos; a.Normal = normal.sqrMagnitude > .01f ? normal.normalized : Vector3.up;
            a.Flying = false;
            if (Enemy(target))
            {
                a.Target = target; a.WasAttached = true; a.Offset = pos - target.corePosition;
                Damage(target, 2.5f, pos);
                Plugin.Log.LogInfo("Warp Kunai landed on " + target.baseNameToken);
            }
            else Plugin.Log.LogInfo("Warp Kunai landed on terrain");
            Sync();
            Impact(pos);
        }

        private void FixedUpdate()
        {
            if (!NetworkServer.active || !body || !body.healthComponent || !body.healthComponent.alive) return;
            if (!firstTick) { firstTick = true; Plugin.Log.LogInfo("Riftwalker server anchor tracking running"); }
            try { TickAnchors(); }
            catch (Exception e) { if (!tickWarned) { tickWarned = true; Plugin.Log.LogError("Riftwalker anchor tracking: " + e); } }
        }
        private void UpdateCooldowns()
        {
            float now = Time.time;
            int max = body && body.skillLocator && body.skillLocator.utility ? Mathf.Max(1, body.skillLocator.utility.maxStock) : 1;
            if (stepCharges > max) stepCharges = max;
            if (stepCharges < max && now >= stepReadyAt)
            {
                stepCharges++;
                stepReadyAt = now + 4f;
            }
            stepTimer = stepCharges < max ? Mathf.Max(0, stepReadyAt - now) : 0f;
            anchorTimer = Mathf.Max(0, anchorReadyAt - now);
        }
        private void TickAnchors()
        {
            // Actual flight is handled by the stock projectile controller and rigidbody.
            for (int i=anchors.Count-1;i>=0;i--)
            {
                var a=anchors[i];
                if (a.Flying)
                {
                    if (!a.Projectile) { anchors.RemoveAt(i); continue; }
                    a.Position=a.Projectile.transform.position;
                }
                else if (a.WasAttached)
                {
                    if (a.Target) a.Position=a.Target.corePosition+a.Offset;
                    if (!Enemy(a.Target)) Drop(a);
                }
            }
            while (anchors.Count > Capacity) RemoveAnchor(0);
            UpdateCooldowns();
            syncTimer -= Time.fixedDeltaTime;
            if (syncTimer <= 0) { syncTimer = .10f; Sync(); }
        }

        private void Drop(Anchor a)
        {
            a.Target = null; a.WasAttached = false;
            if (Physics.Raycast(a.Position, Vector3.down, out var ground, 300f, WorldMask, QueryTriggerInteraction.Ignore))
            { a.Position = ground.point; a.Normal = ground.normal; }
            else { a.Normal = Vector3.up; }
        }

        private static int Select(Ray ray, Vector3[] positions, bool[] flying)
        {
            int index = -1; float best = Mathf.Cos(10f * Mathf.Deg2Rad); float distance = float.MaxValue;
            for (int i = 0; i < positions.Length; i++)
            {
                if (flying[i]) continue;
                var delta = positions[i] - ray.origin;
                float dot = Vector3.Dot(ray.direction.normalized, delta.normalized);
                if (dot > best || (index >= 0 && Mathf.Approximately(dot,best) && delta.sqrMagnitude < distance))
                { index = i; best = dot; distance = delta.sqrMagnitude; }
            }
            return index;
        }

        private Camera PlayerCamera()
        {
            foreach (var rig in CameraRigController.readOnlyInstancesList)
                if (rig && rig.target == gameObject && rig.sceneCam) return rig.sceneCam;
            return null;
        }
        private Ray SelectionRay(Ray fallback)
        {
            var camera = PlayerCamera();
            return camera ? camera.ViewportPointToRay(new Vector3(.5f,.5f,0)) : fallback;
        }
        private void Snapshot(out Vector3[] positions, out bool[] flying)
        {
            positions = new Vector3[anchors.Count]; flying = new bool[anchors.Count];
            for (int i = 0; i < anchors.Count; i++) { positions[i] = anchors[i].Position; flying[i] = anchors[i].Flying; }
        }

        private bool Safe(Vector3 pos)
        {
            // Transform position is the feet of the stock Mercenary body.
            return !Physics.CheckCapsule(pos + Vector3.up * .55f, pos + Vector3.up * 1.65f, .43f, WorldMask, QueryTriggerInteraction.Ignore);
        }

        public void Step(Ray ray)
        {
            Plugin.Log.LogInfo("Rift Step activation reached");
            UpdateCooldowns();
            Snapshot(out var pos, out var flying);
            int selected = Select(SelectionRay(ray), pos, flying);
            Plugin.Log.LogInfo("Rift Step activation; selected=" + selected + ", charges=" + stepCharges);
            if (selected >= 0)
            {
                if (anchorTimer > 0) { Plugin.Log.LogInfo("Anchor warp on cooldown"); return; }
                var a = anchors[selected];
                Vector3 dest = a.Position + a.Normal.normalized * .65f;
                if (Enemy(a.Target))
                {
                    var dir = body.corePosition - a.Target.corePosition;
                    dir.y = 0; if (dir.sqrMagnitude < .01f) dir = -ray.direction;
                    dest = a.Target.footPosition + dir.normalized * (a.Target.radius + body.radius + .4f);
                }
                if (!Safe(dest))
                {
                    bool found = false;
                    for (int i=1;i<=6;i++) { var candidate = dest + Vector3.up * (i*.5f); if (Safe(candidate)) { dest = candidate; found = true; break; } }
                    if (!found) { Plugin.Log.LogInfo("Anchor destination obstructed"); return; }
                }
                Warp(dest);
                anchors.RemoveAt(selected); anchorReadyAt = Time.time + .5f; anchorTimer = .5f;
                if (Enemy(a.Target)) Damage(a.Target,4f,a.Position);
            }
            else
            {
                if (stepCharges <= 0) { Plugin.Log.LogInfo("Directional warp on cooldown"); return; }
                var origin = body.footPosition;
                if (ray.direction.sqrMagnitude < .01f) ray.direction = ((Component)body).transform.forward;
                float range = 15f * Mathf.Max(.1f, body.moveSpeed / 7f);
                if (Physics.SphereCast(origin + Vector3.up * 1.1f, .3f, ray.direction, out var wall, range, WorldMask, QueryTriggerInteraction.Ignore)) range = Mathf.Max(0, wall.distance - .15f);
                var dest = origin + ray.direction * range;
                while (range > .25f && !Safe(dest)) { range -= .5f; dest = origin + ray.direction * range; }
                if (range <= .25f || !Safe(dest)) { Plugin.Log.LogInfo("Directional warp obstructed; range=" + range); return; }
                Warp(dest);
                if (stepCharges >= body.skillLocator.utility.maxStock) stepReadyAt = Time.time + 4f;
                stepCharges--; stepTimer = Mathf.Max(0,stepReadyAt-Time.time);
            }
            Sync();
        }

        private void Warp(Vector3 dest)
        {
            ApplyWarp(body,dest);
            try { body.AddTimedBuff(RoR2Content.Buffs.HiddenInvincibility, .3f); } catch (Exception e) { Plugin.Log.LogWarning("Warp invulnerability: " + e.Message); }
            if (body.characterMotor) body.characterMotor.velocity = Vector3.zero;
            if (identity && identity.netId.Value != 0 && NetworkServer.connections.Count > 0) new WarpSync(identity.netId, dest).Send(NetworkDestination.Clients);
            Plugin.Log.LogInfo("Rift Step teleported to " + dest);
            try { Impact(dest + Vector3.up); } catch (Exception e) { Plugin.Log.LogWarning("Warp effect: " + e.Message); }
        }

        internal static void ApplyWarp(CharacterBody b, Vector3 dest)
        {
            var before = b.footPosition;
            if (b.characterMotor && b.characterMotor.Motor && b.hasEffectiveAuthority)
            {
                var offset = ((Component)b).transform.position - b.footPosition;
                b.characterMotor.Motor.SetPosition(dest + offset, true);
                b.characterMotor.velocity = Vector3.zero;
            }
            else TeleportHelper.TeleportBody(b, dest);
            Plugin.Log.LogInfo("Warp position: " + before + " -> " + b.footPosition + " (requested " + dest + ")");
        }

        public void Blind()
        {
            var consumed = new List<Anchor>();
            foreach (var a in anchors) if (!a.Flying && Enemy(a.Target)) consumed.Add(a);
            // Remove the entire set before applying hits, even if the first one kills the target.
            foreach (var a in consumed) anchors.Remove(a);
            Plugin.Log.LogInfo("Blind Warp consumed " + consumed.Count + " enemy anchors");
            foreach (var a in consumed)
            {
                Impact(a.Position);
                Damage(a.Target,8f,a.Position);
            }
            Sync();
        }

        private void Sync()
        {
            Snapshot(out var positions, out var flying);
            Receive(positions, flying, stepTimer, anchorTimer, stepCharges);
            try { if (identity && identity.netId.Value != 0 && NetworkServer.connections.Count > 0) new AnchorSync(identity.netId, positions, flying, stepTimer, anchorTimer, stepCharges).Send(NetworkDestination.Clients); } catch (Exception e) { if (!syncWarned) { syncWarned=true; Plugin.Log.LogWarning("Anchor network sync: "+e); } }
        }

        internal void Receive(Vector3[] positions, bool[] flying, float step, float anchor, int charges)
        { remotePositions = positions; remoteFlying = flying; remoteStep = Mathf.Max(0,step); remoteAnchor = anchor; remoteCharges = charges; }

        private void LateUpdate()
        {
            if (!body || !body.healthComponent || !body.healthComponent.alive) { ClearVisuals(); return; }
            // The host reads live positions, clients read the replicated positions.
            Vector3[] p = remotePositions;
            bool[] f = remoteFlying;
            if (NetworkServer.active) Snapshot(out p, out f);
            while (visuals.Count > p.Length) { Destroy(visuals[visuals.Count - 1]); visuals.RemoveAt(visuals.Count - 1); }
            while (visuals.Count < p.Length) visuals.Add(CreateVisual());
            for (int i=0;i<p.Length;i++)
            {
                if (!visuals[i]) continue;
                visuals[i].SetActive(!f[i]);
                if (f[i]) continue;
                var motion = p[i] - visuals[i].transform.position;
                visuals[i].transform.position = p[i];
                if (f[i] && motion.sqrMagnitude > .0001f) visuals[i].transform.rotation = Util.QuaternionSafeLookRotation(motion);
            }
        }
        private void OnDestroy() { ClearVisuals(); }
        private void ClearVisuals() { foreach(var v in visuals) if(v) Destroy(v); visuals.Clear(); }
        private static GameObject CreateVisual()
        {
            if (Plugin.KnifeGhost)
            {
                var root = new GameObject("Riftwalker Bandit Kunai");
                foreach (var mf in Plugin.KnifeGhost.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mr = mf.GetComponent<MeshRenderer>();
                    if (!mr || !mf.sharedMesh) continue;
                    var child = new GameObject(mf.name); child.transform.SetParent(root.transform,false);
                    child.transform.localPosition = Plugin.KnifeGhost.transform.InverseTransformPoint(mf.transform.position);
                    child.transform.localRotation = Quaternion.Inverse(Plugin.KnifeGhost.transform.rotation) * mf.transform.rotation;
                    child.transform.localScale = mf.transform.lossyScale;
                    child.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                    child.AddComponent<MeshRenderer>().sharedMaterials = mr.sharedMaterials;
                }
                if (root.transform.childCount > 0) return root;
                Destroy(root);
            }
            if (!starMesh)
            {
                starMesh = new Mesh { name = "RiftwalkerKunaiFallback" };
                starMesh.vertices = new[] {
                    new Vector3(-.09f,0,-.36f),new Vector3(.09f,0,-.36f),
                    new Vector3(-.13f,0,-.12f),new Vector3(.13f,0,-.12f),
                    new Vector3(-.16f,0,0),new Vector3(.16f,0,0),new Vector3(0,0,.46f),
                    new Vector3(0,.045f,0),new Vector3(0,-.045f,0)
                };
                starMesh.triangles=new[]{0,1,2,1,3,2,2,3,4,3,5,4,4,7,6,7,5,6,4,6,8,8,6,5,4,5,7,4,8,5,2,1,0,2,3,1,4,3,2,4,5,3};
                starMesh.RecalculateBounds(); starMesh.RecalculateNormals();
            }
            if (!starMaterial)
            {
                var shader = Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default") ?? Shader.Find("Standard");
                starMaterial = new Material(shader) { color = new Color(.78f,.38f,1f,1f) };
            }
            var obj = new GameObject("Riftwalker Kunai fallback visual");
            obj.AddComponent<MeshFilter>().sharedMesh = starMesh;
            obj.AddComponent<MeshRenderer>().sharedMaterial = starMaterial;
            return obj;
        }

        private void OnGUI()
        {
            if (!body || !body.inputBank || !body.healthComponent || !body.healthComponent.alive) return;
            if (!PlayerCamera() && (!body.hasEffectiveAuthority || !body.isPlayerControlled)) return;
            Camera cam = PlayerCamera();
            if (!cam) cam = Camera.main;
            if (!cam) return;
            var ray = new Ray(body.inputBank.aimOrigin, body.inputBank.aimDirection);
            Vector3[] pList = remotePositions; bool[] fList = remoteFlying;
            if (NetworkServer.active) Snapshot(out pList,out fList);
            int selected = Select(SelectionRay(ray), pList, fList);
            var previous = GUI.color;
            for (int i = 0; i < pList.Length; i++)
            {
                var p = cam.WorldToScreenPoint(pList[i]);
                if (p.z <= 0) continue;
                float size = i == selected ? 24 : (fList[i] ? 6 : 11);
                GUI.color = i == selected ? Color.white : new Color(.7f,.4f,1f,.95f);
                GUI.DrawTexture(new Rect(p.x-size/2, Screen.height-p.y-size/2,size,size), Texture2D.whiteTexture);
            }
            GUI.color = Color.white;
            GUI.Label(new Rect(Screen.width/2f-170,Screen.height-160,340,25), $"Warp anchors: {pList.Length}/{Capacity} | Step: {remoteCharges} ({remoteStep:0.0}s)");
            if (selected >= 0)
            {
                GUI.color = remoteAnchor > 0 ? new Color(.75f,.4f,.9f,.6f) : new Color(.9f,.45f,1f,1f);
                float cx=Screen.width*.5f, cy=Screen.height*.5f;
                GUI.DrawTexture(new Rect(cx-22,cy-1,12,2),Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(cx+10,cy-1,12,2),Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(cx-1,cy-22,2,12),Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(cx-1,cy+10,2,12),Texture2D.whiteTexture);
                GUI.Label(new Rect(cx-60,cy+25,200,25), remoteAnchor > 0 ? "Anchor recharging" : "Anchor selected");
            }
            GUI.color = previous;
        }
    }

    public sealed class RiftKunaiImpact : MonoBehaviour, IProjectileImpactBehavior
    {
        private ProjectileController controller;
        private AnchorController owner;
        private bool landed;
        private void Start()
        {
            if (!NetworkServer.active) return;
            ResolveOwner();
        }
        private bool ResolveOwner()
        {
            if (owner) return true;
            if (!controller) controller=GetComponent<ProjectileController>();
            if (!controller || !controller.owner) return false;
            owner=controller.owner.GetComponent<AnchorController>();
            if (!owner) return false;
            owner.RegisterFlight(this);
            return true;
        }
        public void OnProjectileImpact(ProjectileImpactInfo info)
        {
            if (!NetworkServer.active || landed || !info.collider || !ResolveOwner()) return;
            var hb=info.collider.GetComponent<HurtBox>();
            CharacterBody target=hb && hb.healthComponent ? hb.healthComponent.body : null;
            if (target && target.gameObject == controller.owner) return;
            if (target && target.teamComponent && controller.owner.GetComponent<TeamComponent>() &&
                target.teamComponent.teamIndex == controller.owner.GetComponent<TeamComponent>().teamIndex) return;
            if (!target && info.collider.gameObject.layer != LayerIndex.world.intVal) return;
            landed=true;
            try { owner.Land(this, info.estimatedPointOfImpact, -transform.forward, target); }
            catch(Exception e) { Plugin.Log.LogError("Kunai impact failed: "+e); }
            NetworkServer.Destroy(gameObject);
        }
    }

    public sealed class AnchorSync : INetMessage
    {
        private NetworkInstanceId id;
        private Vector3[] positions;
        private bool[] flying;
        private float step, anchor;
        private int charges;
        public AnchorSync() { }
        public AnchorSync(NetworkInstanceId id, Vector3[] p, bool[] f, float s, float a, int c) { this.id=id; positions=p; flying=f; step=s; anchor=a; charges=c; }
        public void Serialize(NetworkWriter w) {
            w.Write(id); w.Write(positions.Length);
            for (int i=0;i<positions.Length;i++) { w.Write(positions[i]); w.Write(flying[i]); }
            w.Write(step); w.Write(anchor); w.Write(charges);
        }
        public void Deserialize(NetworkReader r) {
            id=r.ReadNetworkId(); int n=r.ReadInt32();
            if (n<0 || n>4096) throw new InvalidOperationException("Invalid anchor count");
            positions=new Vector3[n]; flying=new bool[n];
            for(int i=0;i<n;i++) { positions[i]=r.ReadVector3(); flying[i]=r.ReadBoolean(); }
            step=r.ReadSingle(); anchor=r.ReadSingle(); charges=r.ReadInt32();
        }
        public void OnReceived() {
            if (NetworkServer.active) return;
            var obj=Util.FindNetworkObject(id);
            if (obj && obj.TryGetComponent<AnchorController>(out var controller)) controller.Receive(positions,flying,step,anchor,charges);
        }
    }
    public sealed class WarpSync : INetMessage
    {
        private NetworkInstanceId id; private Vector3 dest;
        public WarpSync() { }
        public WarpSync(NetworkInstanceId id, Vector3 dest) { this.id=id; this.dest=dest; }
        public void Serialize(NetworkWriter w) { w.Write(id); w.Write(dest); }
        public void Deserialize(NetworkReader r) { id=r.ReadNetworkId(); dest=r.ReadVector3(); }
        public void OnReceived() {
            if (NetworkServer.active) return;
            var obj=Util.FindNetworkObject(id);
            if (!obj) return;
            var b=obj.GetComponent<CharacterBody>();
            if (b && b.hasEffectiveAuthority) {
                AnchorController.ApplyWarp(b,dest);
                if (b.characterMotor) b.characterMotor.velocity=Vector3.zero;
            }
        }
    }
}
