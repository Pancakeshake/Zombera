// IndoorActivityEngine.cs — Pure data-only indoor resident state machine inside Zombera.Sim
// (noEngineReferences: true). Evaluates lightweight states at distance ("in bed", "exercising", "eating",
// "two people talking", "working", "sheltering", "fleeing") and promotes paired room poses at close range (T3).

using System;
using System.Collections.Generic;
using Zombera.World.Population;

namespace Zombera.Sim.Indoor
{
    public enum IndoorActivityKind
    {
        Sleeping = 0,
        Eating = 1,
        Exercising = 2,
        Talking = 3,
        Working = 4,
        Relaxing = 5,
        Sheltering = 6,
        Fleeing = 7
    }

    public readonly struct IndoorResidentInput
    {
        public readonly int PersonId;
        public readonly int HouseholdId;
        public readonly bool AtWorkBuilding;
        public readonly bool Barricaded;
        public readonly PersonState LifeState;

        public IndoorResidentInput(int personId, int householdId, bool atWorkBuilding, bool barricaded, PersonState lifeState)
        {
            PersonId = personId;
            HouseholdId = householdId;
            AtWorkBuilding = atWorkBuilding;
            Barricaded = barricaded;
            LifeState = lifeState;
        }
    }

    public struct IndoorResidentEvaluation
    {
        public int PersonId;
        public IndoorActivityKind Activity;
        public string Label;
        public string RoomRole;
        public int ConversationPartnerId;
    }

    public static class IndoorActivityEngine
    {
        /// <summary>Evaluates a deterministic data-only state for one resident at the given hour and outbreak progress.</summary>
        public static IndoorResidentEvaluation EvaluateSingle(in IndoorResidentInput resident, float hourOfDay, float outbreak01)
        {
            var eval = new IndoorResidentEvaluation
            {
                PersonId = resident.PersonId,
                ConversationPartnerId = -1
            };

            if (resident.LifeState == PersonState.Turned || resident.LifeState == PersonState.Collapsed)
            {
                eval.Activity = IndoorActivityKind.Fleeing;
                eval.Label = resident.LifeState == PersonState.Turned ? "turned inside" : "collapsed";
                eval.RoomRole = "living";
                return eval;
            }

            if (outbreak01 >= 0.35f)
            {
                eval.Activity = resident.Barricaded ? IndoorActivityKind.Sheltering : IndoorActivityKind.Fleeing;
                eval.Label = resident.Barricaded ? "sheltering (barricaded)" : "panicking indoors";
                eval.RoomRole = resident.Barricaded ? "living" : "hall";
                return eval;
            }

            var slot = ((int)SimMath.FloorToInt(SimMath.Repeat(hourOfDay, 24f) * 2f) + (resident.PersonId * 7)) & 0x7FFFFFFF;
            var h = SimMath.Repeat(hourOfDay, 24f);

            if (resident.AtWorkBuilding && h >= 8.5f && h < 17.5f)
            {
                eval.Activity = (slot % 5 == 0) ? IndoorActivityKind.Talking : IndoorActivityKind.Working;
                eval.Label = eval.Activity == IndoorActivityKind.Talking ? "talking with coworker" : "working";
                eval.RoomRole = "work";
                return eval;
            }

            if (h < 6.5f || h >= 22.5f)
            {
                eval.Activity = IndoorActivityKind.Sleeping;
                eval.Label = "in bed";
                eval.RoomRole = "bedroom";
                return eval;
            }

            if ((h >= 6.5f && h < 8.5f) || (h >= 12f && h < 13.5f) || (h >= 18f && h < 20f))
            {
                var roll = slot % 4;
                if (roll == 0)
                {
                    eval.Activity = IndoorActivityKind.Exercising;
                    eval.Label = "exercising";
                    eval.RoomRole = "living";
                }
                else
                {
                    eval.Activity = IndoorActivityKind.Eating;
                    eval.Label = "eating";
                    eval.RoomRole = "kitchen";
                }
                return eval;
            }

            var dayRoll = slot % 6;
            if (dayRoll == 0)
            {
                eval.Activity = IndoorActivityKind.Exercising;
                eval.Label = "exercising";
                eval.RoomRole = "living";
            }
            else if (dayRoll <= 2)
            {
                eval.Activity = IndoorActivityKind.Talking;
                eval.Label = "talking";
                eval.RoomRole = "living";
            }
            else
            {
                eval.Activity = IndoorActivityKind.Relaxing;
                eval.Label = "relaxing at home";
                eval.RoomRole = "living";
            }
            return eval;
        }

        /// <summary>Evaluates all residents in one building and pairs talking residents so they face each other.</summary>
        public static void EvaluateBuilding(
            IReadOnlyList<IndoorResidentInput> residents,
            float hourOfDay,
            float outbreak01,
            List<IndoorResidentEvaluation> output)
        {
            output.Clear();
            if (residents == null || residents.Count == 0) return;

            for (var i = 0; i < residents.Count; i++)
                output.Add(EvaluateSingle(residents[i], hourOfDay, outbreak01));

            var pendingTalker = -1;
            for (var i = 0; i < output.Count; i++)
            {
                if (output[i].Activity != IndoorActivityKind.Talking) continue;
                if (pendingTalker < 0)
                {
                    pendingTalker = i;
                }
                else
                {
                    var a = output[pendingTalker];
                    var b = output[i];
                    a.ConversationPartnerId = b.PersonId;
                    b.ConversationPartnerId = a.PersonId;
                    a.Label = "two people talking";
                    b.Label = "two people talking";
                    output[pendingTalker] = a;
                    output[i] = b;
                    pendingTalker = -1;
                }
            }
        }
    }
}
