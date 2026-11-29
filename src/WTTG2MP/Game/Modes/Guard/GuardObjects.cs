using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Interp;
using WTTG2MP.Core.State;

namespace WTTG2MP.Game.Modes.Guard
{
    /// <summary>
    /// Mode A: the delivered boxes, the motion sensors and the doll maker's marker of the loaded world, read and driven through
    /// the game's own members (decompile: ProductsManager, ShippedProductObject, MotionSensorManager/Object, DollMakerManager,
    /// DollMakerMarkerBehaviour/Trigger). Same code in both worlds: the host reads its world for the guard world state and
    /// applies the guard's requests; the guest reads what its world shows and performs the planner's steps.
    /// </summary>
    internal static class GuardObjects
    {
        // boxes
        internal static readonly AccessTools.FieldRef<ProductsManager, List<ShippedProductObject>> Shipped =
            AccessTools.FieldRefAccess<ProductsManager, List<ShippedProductObject>>("currentShippedProducts");
        static readonly MethodInfo DirectShip = AccessTools.Method(typeof(ProductsManager), "directShipProduct");
        static readonly MethodInfo BackToPool = AccessTools.Method(typeof(ProductsManager), "productWasPickedUp");
        static readonly AccessTools.FieldRef<ShippedProductObject, ShadowMarketProductDefinition> BoxProduct =
            AccessTools.FieldRefAccess<ShippedProductObject, ShadowMarketProductDefinition>("myProduct");
        static readonly AccessTools.FieldRef<ShippedProductObject, InteractionHook> BoxHook =
            AccessTools.FieldRefAccess<ShippedProductObject, InteractionHook>("myInteractionHook");
        static readonly AccessTools.FieldRef<ShippedProductObject, AudioFileDefinition> BoxPickUpSound =
            AccessTools.FieldRefAccess<ShippedProductObject, AudioFileDefinition>("pickUpPackageSFX");
        internal static readonly MethodInfo BoxPickUp = AccessTools.Method(typeof(ShippedProductObject), "pickUpPackage");
        static readonly AccessTools.FieldRef<ProductsManager, PooledStack<ShippedProductObject>> Pool =
            AccessTools.FieldRefAccess<ProductsManager, PooledStack<ShippedProductObject>>("shippedProductPool");
        static readonly AccessTools.FieldRef<DroneBehaviour, List<ShippedProductObject>> DroneQueue =
            AccessTools.FieldRefAccess<DroneBehaviour, List<ShippedProductObject>>("pendingProducts");
        static readonly AccessTools.FieldRef<DroneBehaviour, ShippedProductObject> DroneCarries =
            AccessTools.FieldRefAccess<DroneBehaviour, ShippedProductObject>("currentShippingProduct");

        // sensors
        internal static readonly AccessTools.FieldRef<MotionSensorManager, List<MotionSensorObject>> Owned =
            AccessTools.FieldRefAccess<MotionSensorManager, List<MotionSensorObject>>("currentlyOwnedMotionSensors");
        static readonly AccessTools.FieldRef<MotionSensorManager, MotionSensorObject> Carried =
            AccessTools.FieldRefAccess<MotionSensorManager, MotionSensorObject>("currentActiveMotionSensor");
        static readonly AccessTools.FieldRef<MotionSensorManager, MotionSensorManagerData> SensorData =
            AccessTools.FieldRefAccess<MotionSensorManager, MotionSensorManagerData>("myData");
        static readonly MethodInfo SpawnSensorMethod = AccessTools.Method(typeof(MotionSensorManager), "spawnMotionSensor");
        static readonly FieldInfo PlacedEvent = AccessTools.Field(typeof(MotionSensorManager), "MotionSensorPlaced");
        static readonly FieldInfo ReturnedEvent = AccessTools.Field(typeof(MotionSensorManager), "MotionSensorWasReturned");
        static readonly AccessTools.FieldRef<MotionSensorObject, bool> SensorPlacedFlag = AccessTools.FieldRefAccess<MotionSensorObject, bool>("amPlaced");
        static readonly AccessTools.FieldRef<MotionSensorObject, MeshRenderer> SensorMesh = AccessTools.FieldRefAccess<MotionSensorObject, MeshRenderer>("myMeshRenderer");
        static readonly AccessTools.FieldRef<MotionSensorObject, InteractionHook> SensorHook = AccessTools.FieldRefAccess<MotionSensorObject, InteractionHook>("myInteractionHook");
        internal static readonly MethodInfo SensorTake = AccessTools.Method(typeof(MotionSensorObject), "enterPlacementMode");
        static readonly AccessTools.FieldRef<MotionSensorPlacementBehaviour, MeshRenderer> PreviewMesh =
            AccessTools.FieldRefAccess<MotionSensorPlacementBehaviour, MeshRenderer>("motionSensorObjectMeshRenderer");

        // the doll maker's marker
        static readonly AccessTools.FieldRef<DollMakerManager, DollMakerMarkerBehaviour> Marker =
            AccessTools.FieldRefAccess<DollMakerManager, DollMakerMarkerBehaviour>("theMaker");
        static readonly AccessTools.FieldRef<DollMakerManager, DollMakerMarkerTrigger[]> Triggers =
            AccessTools.FieldRefAccess<DollMakerManager, DollMakerMarkerTrigger[]>("markerTriggers");
        static readonly AccessTools.FieldRef<DollMakerManager, int> ActiveUnit = AccessTools.FieldRefAccess<DollMakerManager, int>("activeUnitNumber");
        internal static readonly AccessTools.FieldRef<DollMakerManager, Vector3> MarkerHomePos = AccessTools.FieldRefAccess<DollMakerManager, Vector3>("markerDefaultSpawnPOS");
        internal static readonly AccessTools.FieldRef<DollMakerManager, Vector3> MarkerHomeRot = AccessTools.FieldRefAccess<DollMakerManager, Vector3>("markerDefaultSpawnROT");
        static readonly AccessTools.FieldRef<DollMakerMarkerBehaviour, MeshRenderer> MarkerMesh = AccessTools.FieldRefAccess<DollMakerMarkerBehaviour, MeshRenderer>("myMesh");
        static readonly AccessTools.FieldRef<DollMakerMarkerBehaviour, InteractionHook> MarkerHook = AccessTools.FieldRefAccess<DollMakerMarkerBehaviour, InteractionHook>("myInteractionHook");
        internal static readonly MethodInfo MarkerTake = AccessTools.Method(typeof(DollMakerMarkerBehaviour), "wasPickedUp");
        static readonly AccessTools.FieldRef<DollMakerMarkerTrigger, bool> TriggerLockedOut = AccessTools.FieldRefAccess<DollMakerMarkerTrigger, bool>("lockedOut");
        internal static readonly MethodInfo TriggerPlace = AccessTools.Method(typeof(DollMakerMarkerTrigger), "placeMarker");

        public static ProductsManager Products { get { return GameManager.ManagerSlinger != null ? GameManager.ManagerSlinger.ProductsManager : null; } }
        public static MotionSensorManager Sensors { get { return GameManager.ManagerSlinger != null ? GameManager.ManagerSlinger.MotionSensorManager : null; } }
        public static DollMakerManager DollMaker { get { return EnemyManager.DollMakerManager; } }

        static Vec3 V(Vector3 v) { return new Vec3(v.x, v.y, v.z); }
        static Vector3 U(Vec3 v) { return new Vector3(v.X, v.Y, v.Z); }

        // ------------------------------------------------------------------ boxes

        public static List<ShippedProductObject> ShippedNow()
        {
            ProductsManager pm = Products;
            return pm != null ? Shipped(pm) : null;
        }

        public static byte ProductOf(ShippedProductObject box)
        {
            ShadowMarketProductDefinition d = BoxProduct(box);
            return d != null ? (byte)d.productID : (byte)255;
        }

        static DroneBehaviour Drone { get { return GameManager.BehaviourManager != null ? GameManager.BehaviourManager.DroneBehaviour : null; } }

        static bool WaitsForDrone(ShippedProductObject box)
        {
            DroneBehaviour d = Drone;
            List<ShippedProductObject> q = d != null ? DroneQueue(d) : null;
            return q != null && q.Contains(box);
        }

        /// <summary>
        /// Where the box is in the game's delivery (decisions R104). The pool makes its boxes under the products' parent, which is
        /// also where <c>DroneDrop</c> puts a delivered one, so a box waiting for the busy drone has the parent of a landed box.
        /// </summary>
        public static BoxPhase Phase(ShippedProductObject box)
        {
            ProductsManager pm = Products;
            return Deliveries.PhaseOf(pm != null && box.transform.parent == pm.ShippedProductParent, WaitsForDrone(box));
        }

        /// <summary>The drone has let go of it (DroneDrop puts it under the products' parent and it is not waiting for the drone).</summary>
        public static bool Landed(ShippedProductObject box)
        {
            return Phase(box) == BoxPhase.Landed;
        }

        /// <summary>
        /// Host, mode A: a picked-up box the game just put back into its pool comes out again until the pick-up's one-second timer
        /// has moved it to the origin (<see cref="PoolHold{T}"/>, decisions R104). False when it is not on top of the pool.
        /// </summary>
        public static bool TakeFromPool(ShippedProductObject box)
        {
            ProductsManager pm = Products;
            PooledStack<ShippedProductObject> pool = pm != null ? Pool(pm) : null;
            if (pool == null || pool.Count == 0 || pool.Peek() != box) return false;
            pool.Pop();
            return true;
        }

        public static void BackIntoPool(ShippedProductObject box)
        {
            ProductsManager pm = Products;
            PooledStack<ShippedProductObject> pool = pm != null ? Pool(pm) : null;
            if (pool != null && box != null && !pool.Contains(box)) pool.Push(box);
        }

        /// <summary>The game's pick-up timer has run on it (it moves the box to the origin one second after the pick-up).</summary>
        public static bool AtOrigin(ShippedProductObject box)
        {
            return box.transform.position.sqrMagnitude < 1e-6f;
        }

        public static Vec3 PositionOf(Component c) { return V(c.transform.position); }

        static ShadowMarketProductDefinition Definition(byte product)
        {
            ProductsManager pm = Products;
            if (pm == null) throw new InvalidOperationException("no ProductsManager");
            foreach (ShadowMarketProductDefinition d in pm.ShadowMarketProducts)
                if (d != null && (byte)d.productID == product) return d;
            throw new InvalidOperationException("no shop product " + product);
        }

        static ShippedProductObject Newest()
        {
            List<ShippedProductObject> l = ShippedNow();
            return l != null && l.Count > 0 ? l[l.Count - 1] : null;
        }

        /// <summary>Guest: the host's drone brings a box; the guest's drone flies the same delivery (the game's ShipProduct).</summary>
        public static ShippedProductObject Ship(byte product)
        {
            Products.ShipProduct(Definition(product));
            return Newest();
        }

        /// <summary>Guest: a box that is already down (a late join): the game's direct shipping, then at the host's spot.</summary>
        public static ShippedProductObject PlaceDirect(byte product, bool hasPos, Vec3 pos)
        {
            DirectShip.Invoke(Products, new object[] { Definition(product) });
            ShippedProductObject box = Newest();
            if (box != null && hasPos) box.transform.position = U(pos) + Vector3.up * 0.02f;
            return box;
        }

        /// <summary>
        /// Guest: a box someone picked up in the host's world vanishes here the way the game's pick-up hides it, without putting
        /// anything into the guest's inventory, and goes back to the guest's pool. <paramref name="sound"/>: the guard's own pick-up.
        /// A box still waiting for the guest's drone leaves its queue first. A box the guest's drone still carries is only hidden
        /// (false): the drone drops it later, and only then may it go back to the pool (<see cref="FinishRemoval"/>), or the pool
        /// could give the drone's own box to the next delivery.
        /// </summary>
        public static bool RemoveBox(ShippedProductObject box, bool sound)
        {
            if (box == null) return true;
            if (sound)
            {
                AudioHubObject hub = box.GetComponent<AudioHubObject>();
                AudioFileDefinition sfx = BoxPickUpSound(box);
                if (hub != null && sfx != null) hub.PlaySound(sfx);
            }
            DroneBehaviour d = Drone;
            List<ShippedProductObject> q = d != null ? DroneQueue(d) : null;
            if (q != null) q.Remove(box);
            Hide(box);
            if (Phase(box) == BoxPhase.Flying && d != null && DroneCarries(d) == box) return false;
            FinishRemoval(box);
            return true;
        }

        /// <summary>Guest: a removed box the drone carried is down now (or no longer the drone's): hidden again, then back to the pool.</summary>
        public static bool FinishRemoval(ShippedProductObject box)
        {
            if (box == null) return true;
            if (Phase(box) == BoxPhase.Flying)
            {
                DroneBehaviour d = Drone;
                if (d != null && DroneCarries(d) == box) return false;
            }
            Hide(box); // DroneDrop made it a falling body again
            box.transform.position = Vector3.zero;
            box.transform.rotation = Quaternion.identity;
            List<ShippedProductObject> l = ShippedNow();
            if (l != null && l.Contains(box)) BackToPool.Invoke(Products, new object[] { box });
            return true;
        }

        static void Hide(ShippedProductObject box)
        {
            MeshRenderer mr = box.GetComponent<MeshRenderer>();
            if (mr != null) mr.enabled = false;
            MeshCollider mc = box.GetComponent<MeshCollider>();
            if (mc != null) mc.enabled = false;
            Rigidbody rb = box.GetComponent<Rigidbody>();
            if (rb != null) rb.isKinematic = true;
            InteractionHook hook = BoxHook(box);
            if (hook != null) hook.ForceLock = true;
        }

        /// <summary>Guest: the guest's landed box is put where the host's lies (it lies far from it, decisions R104).</summary>
        public static void SettleBox(ShippedProductObject box, Vec3 pos)
        {
            if (box == null) return;
            Rigidbody rb = box.GetComponent<Rigidbody>();
            if (rb != null && !rb.isKinematic)
            {
                rb.velocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            box.transform.position = U(pos) + Vector3.up * 0.02f;
        }

        // ------------------------------------------------------------------ sensors

        public static List<MotionSensorObject> OwnedSensors()
        {
            MotionSensorManager m = Sensors;
            return m != null ? Owned(m) : null;
        }

        public static MotionSensorObject CarriedSensor()
        {
            MotionSensorManager m = Sensors;
            return m != null ? Carried(m) : null;
        }

        public static int SlotOf(MotionSensorObject s)
        {
            List<MotionSensorObject> l = OwnedSensors();
            return l != null && s != null ? l.IndexOf(s) : -1;
        }

        public static bool SensorShown(MotionSensorObject s)
        {
            MeshRenderer mr = SensorMesh(s);
            return mr != null && mr.enabled;
        }

        public static GuardSensor Describe(MotionSensorObject s, int slot, MotionSensorObject guardCarries)
        {
            var g = new GuardSensor { Slot = (byte)slot, Pos = V(s.transform.position), Rot = V(s.transform.eulerAngles), Location = (byte)s.Location };
            MotionSensorObject carried = CarriedSensor();
            if (guardCarries != null && s == guardCarries) g.Where = SensorWhere.Guard;
            else if (carried != null && s == carried) g.Where = SensorWhere.Hacker;
            else if (s.Placed) g.Where = SensorWhere.Placed;
            else if (SensorShown(s)) g.Where = SensorWhere.Home;
            else g.Where = SensorWhere.Hacker; // hidden and not placed: in someone's hands
            return g;
        }

        /// <summary>Guest: the hacker bought one more sensor; the guest's manager spawns it on the next shelf spot (the same order in both worlds).</summary>
        public static void SpawnSensor() { SpawnSensorMethod.Invoke(Sensors, null); }

        public static void HideSensor(MotionSensorObject s)
        {
            SensorPlacedFlag(s) = false; // also stops it tripping
            MeshRenderer mr = SensorMesh(s);
            if (mr != null) mr.enabled = false;
            InteractionHook hook = SensorHook(s);
            if (hook != null) hook.ForceLock = true;
        }

        /// <summary>Puts a sensor where the host has it, the way the game restores a saved one (no sound, no player state).</summary>
        public static void SetPlaced(MotionSensorObject s, Vec3 pos, Vec3 rot, byte location)
        {
            s.SetPlaceMe(SerTrans.Convert(U(pos), U(rot)), (PLAYER_LOCATION)location);
            MeshRenderer mr = SensorMesh(s);
            if (mr != null) mr.enabled = true;
            InteractionHook hook = SensorHook(s);
            if (hook != null) hook.ForceLock = false;
        }

        public static void SendHome(MotionSensorObject s) { s.SpawnMe(s.SpawnLocation, s.SpawnRotation); }

        /// <summary>Guest: the guard loses the sensor it carried (the host decided otherwise): leave the placement mode.</summary>
        public static void DropCarried()
        {
            MotionSensorManager m = Sensors;
            if (m == null) return;
            Carried(m) = null;
            if (StateManager.PlayerState == PLAYER_STATE.MOTION_SENSOR_PLACEMENT) StateManager.PlayerState = PLAYER_STATE.ROAMING;
            UIInventoryManager.HideMotionSensor();
            MotionSensorPlacementBehaviour p = UnityEngine.Object.FindObjectOfType<MotionSensorPlacementBehaviour>();
            if (p != null && PreviewMesh(p) != null) PreviewMesh(p).enabled = false;
        }

        /// <summary>
        /// Guest: the host refused the guard's placement or return, which the game's click had already begun in the guard's world
        /// (the preview and the inventory icon hidden): the guard still carries the sensor, so both come back.
        /// </summary>
        public static void StillCarried()
        {
            if (CarriedSensor() == null) return;
            UIInventoryManager.ShowMotionSensor();
            MotionSensorPlacementBehaviour p = UnityEngine.Object.FindObjectOfType<MotionSensorPlacementBehaviour>();
            if (p != null && PreviewMesh(p) != null) PreviewMesh(p).enabled = true;
        }

        /// <summary>
        /// Host: the guard took a sensor. It disappears from the host's world without the host's player entering the placement
        /// mode (the game's pick-up would): hidden, out of the save's placed list, off the PC's sensor menu.
        /// </summary>
        public static void HostTake(MotionSensorObject s)
        {
            MotionSensorManager m = Sensors;
            if (s.Placed)
            {
                MotionSensorManagerData d = SensorData(m);
                if (d != null)
                {
                    d.CurrentlyPlacedMotionSensors.Remove(s.transform.position.GetHashCode());
                    DataManager.Save(d);
                }
                Raise(ReturnedEvent, m, s); // the menu's clear (the only listener)
            }
            HideSensor(s);
        }

        /// <summary>Host: the guard placed the sensor: placed like a saved one, in the save's list and on the PC's sensor menu.</summary>
        public static void HostPlace(MotionSensorObject s, Vec3 pos, Vec3 rot, byte location)
        {
            MotionSensorManager m = Sensors;
            SetPlaced(s, pos, rot, location);
            MotionSensorManagerData d = SensorData(m);
            if (d != null)
            {
                int key = s.transform.position.GetHashCode();
                d.CurrentlyPlacedMotionSensors[key] = new MotionSensorPlacementData((PLAYER_LOCATION)location, SerTrans.Convert(s.transform.position, s.transform.rotation.eulerAngles));
                DataManager.Save(d);
            }
            Raise(PlacedEvent, m, s); // the menu's add (the only listener)
        }

        static void Raise(FieldInfo f, MotionSensorManager m, MotionSensorObject s)
        {
            var d = f != null ? f.GetValue(m) as Delegate : null;
            if (d != null) d.DynamicInvoke(s);
        }

        // ------------------------------------------------------------------ the marker

        public static DollMakerMarkerBehaviour MarkerObject()
        {
            DollMakerManager dm = DollMaker;
            return dm != null ? Marker(dm) : null;
        }

        public static DollMakerMarkerTrigger[] MarkerTriggers()
        {
            DollMakerManager dm = DollMaker;
            return dm != null ? Triggers(dm) : null;
        }

        public static bool MarkerShown()
        {
            DollMakerMarkerBehaviour m = MarkerObject();
            MeshRenderer mr = m != null ? MarkerMesh(m) : null;
            return mr != null && mr.enabled;
        }

        public static int ActiveUnitNumber()
        {
            DollMakerManager dm = DollMaker;
            return dm != null ? ActiveUnit(dm) : 0;
        }

        public static DollMakerMarkerTrigger TriggerOf(int unit)
        {
            DollMakerMarkerTrigger[] t = MarkerTriggers();
            if (t == null) return null;
            foreach (DollMakerMarkerTrigger x in t) if (x != null && x.UnitNumber == unit) return x;
            return null;
        }

        public static bool LockedOut(DollMakerMarkerTrigger t) { return TriggerLockedOut(t); }

        /// <summary>Some tenant door takes the marker right now (the game activates them while the player holds it).</summary>
        public static bool AnyTriggerActive()
        {
            DollMakerMarkerTrigger[] t = MarkerTriggers();
            if (t == null) return false;
            foreach (DollMakerMarkerTrigger x in t)
            {
                if (x == null) continue;
                InteractionHook h = x.GetComponent<InteractionHook>();
                if (h != null && !h.ForceLock) return true;
            }
            return false;
        }

        public static void ReadMarker(GuardWorldState s, bool guardHasIt)
        {
            s.OpenUnits.Clear();
            DollMakerMarkerTrigger[] t = MarkerTriggers();
            if (t != null)
                foreach (DollMakerMarkerTrigger x in t)
                    if (x != null && !TriggerLockedOut(x) && s.OpenUnits.Count < GuardWorldState.MaxUnits) s.OpenUnits.Add(x.UnitNumber);
            s.OpenUnits.Sort();
            DollMakerMarkerBehaviour m = MarkerObject();
            s.MarkerUnit = 0;
            s.MarkerPos = new Vec3();
            s.MarkerRot = new Vec3();
            if (m == null) s.Marker = MarkerWhere.None;
            else if (MarkerShown())
            {
                s.Marker = MarkerWhere.Placed;
                s.MarkerPos = V(m.transform.position);
                s.MarkerRot = V(m.transform.eulerAngles);
                s.MarkerUnit = ActiveUnitNumber();
            }
            else if (guardHasIt) s.Marker = MarkerWhere.Guard;
            else if (AnyTriggerActive()) s.Marker = MarkerWhere.Hacker;
            else s.Marker = MarkerWhere.None;
        }

        public static void ShowMarker(Vec3 pos, Vec3 rot)
        {
            DollMakerMarkerBehaviour m = MarkerObject();
            if (m == null) throw new InvalidOperationException("no marker");
            m.transform.position = U(pos);
            m.transform.rotation = Quaternion.Euler(U(rot));
            MeshRenderer mr = MarkerMesh(m);
            if (mr != null) mr.enabled = true;
            InteractionHook h = MarkerHook(m);
            if (h != null) h.ForceLock = false;
        }

        public static void HideMarker()
        {
            DollMakerMarkerBehaviour m = MarkerObject();
            if (m == null) return;
            MeshRenderer mr = MarkerMesh(m);
            if (mr != null) mr.enabled = false;
            InteractionHook h = MarkerHook(m);
            if (h != null) h.ForceLock = true;
        }

        /// <summary>The tenant doors take the marker (only the units still open on the host) or none do.</summary>
        public static void SetTriggers(bool on, ICollection<int> openUnits)
        {
            DollMakerMarkerTrigger[] t = MarkerTriggers();
            if (t == null) return;
            foreach (DollMakerMarkerTrigger x in t)
            {
                if (x == null) continue;
                if (on && (openUnits == null || openUnits.Contains(x.UnitNumber))) x.Activate();
                else x.DeActivate();
            }
        }
    }
}
