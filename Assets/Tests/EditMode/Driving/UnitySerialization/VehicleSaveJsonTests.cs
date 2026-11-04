// Unity-only JsonUtility coverage for the saved-car payload; the flat offline suite stays UnityEngine-free.
using NUnit.Framework;
using UnityEngine;
using Zombera.Core;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class VehicleSaveJsonTests
    {
        [Test]
        public void PayloadRoundTrip_KeepsEveryFieldIncludingArmourZero()
        {
            var data = new VehicleSaveData { worldSeed = 4242, hasData = true };
            data.vehicles.Add(new VehicleSaveEntry
            {
                worldSeed = 77,
                kind = VehicleRestoreKinds.Traffic,
                sourceName = string.Empty,
                homeX = 1.5f,
                homeZ = 2.5f,
                modelKey = "Black_Jeep",
                x = 11f,
                y = 1.25f,
                z = 12f,
                yaw = 0.75f,
                health = 0f,
                armourLevel = 0,
                wasSeated = true
            });
            data.unresolved.Add(new VehicleSaveEntry
            {
                kind = VehicleRestoreKinds.Parked,
                sourceName = "ParkedCar_D2_4",
                modelKey = "Mystery",
                armourLevel = 0
            });

            var json = JsonUtility.ToJson(data);
            var copy = JsonUtility.FromJson<VehicleSaveData>(json);

            Assert.IsTrue(copy.hasData);
            Assert.AreEqual(4242, copy.worldSeed);
            Assert.AreEqual(1, copy.vehicles.Count);
            Assert.AreEqual(1, copy.unresolved.Count);

            var restored = copy.vehicles[0];
            Assert.AreEqual(77, restored.worldSeed);
            Assert.AreEqual(VehicleRestoreKinds.Traffic, restored.kind);
            Assert.AreEqual(string.Empty, restored.sourceName);
            Assert.AreEqual(1.5f, restored.homeX, 0.0001f);
            Assert.AreEqual(2.5f, restored.homeZ, 0.0001f);
            Assert.AreEqual("Black_Jeep", restored.modelKey);
            Assert.AreEqual(11f, restored.x, 0.0001f);
            Assert.AreEqual(1.25f, restored.y, 0.0001f);
            Assert.AreEqual(12f, restored.z, 0.0001f);
            Assert.AreEqual(0.75f, restored.yaw, 0.0001f);
            Assert.AreEqual(0f, restored.health, 0.0001f);
            Assert.AreEqual(0, restored.armourLevel);
            Assert.IsTrue(restored.wasSeated);
        }

        [Test]
        public void WholeSaveRoundTrip_KeepsVehicles()
        {
            var save = new GameSaveData();
            save.vehicles = new VehicleSaveData { worldSeed = 9, hasData = true };
            save.vehicles.vehicles.Add(new VehicleSaveEntry
            {
                worldSeed = 9,
                kind = VehicleRestoreKinds.Parked,
                sourceName = "ParkedCar_D1_1",
                homeX = 10f,
                homeZ = 20f,
                modelKey = "Sedan",
                x = 30f,
                y = 0.5f,
                z = 40f,
                yaw = 1f,
                health = 55f,
                armourLevel = 0
            });

            var copy = JsonUtility.FromJson<GameSaveData>(JsonUtility.ToJson(save));

            Assert.IsNotNull(copy.vehicles);
            Assert.IsTrue(copy.vehicles.hasData);
            Assert.AreEqual(1, copy.vehicles.vehicles.Count);
            Assert.AreEqual(9, copy.vehicles.vehicles[0].worldSeed);
            Assert.AreEqual("ParkedCar_D1_1", copy.vehicles.vehicles[0].sourceName);
            Assert.AreEqual(10f, copy.vehicles.vehicles[0].homeX, 0.0001f);
            Assert.AreEqual(0, copy.vehicles.vehicles[0].armourLevel);
        }

        [Test]
        public void OldJsonWithoutVehicles_HasNothingToRestore_AndDoesNotThrow()
        {
            var old = JsonUtility.FromJson<GameSaveData>("{\"metadata\":{\"slotId\":\"old\"}}");

            Assert.DoesNotThrow(() => _ = old.vehicles);
            Assert.IsTrue(old.vehicles == null
                          || old.vehicles.vehicles == null
                          || old.vehicles.vehicles.Count == 0);
            Assert.IsTrue(old.vehicles == null || !old.vehicles.hasData);
        }
    }
}
