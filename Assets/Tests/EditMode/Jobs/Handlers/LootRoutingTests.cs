// Per-container routing after I4: registration posts exactly one "search" job, unregister/destroy
// cancels it, and a re-register posts exactly one again — never a second job for one container.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;
using Zombera.Jobs.Handlers;

namespace Zombera.Tests.Jobs
{
    public sealed class LootRoutingTests
    {
        private const string ContainerId = "house:h1:0";

        [Test]
        public void RegisteredPostsExactlyOneSearchJob()
        {
            var posters = new FakePosters();

            posters.Apply(ContainerRegistryChangeKind.Registered, ContainerId);

            Assert.AreEqual(1, posters.SearchCount, "exactly one search job");
            Assert.AreEqual(1, posters.Posted, "the registration posts once");
            Assert.AreEqual(ScavengeJobArgs.SearchTypeId, posters.LastTypeId);
        }

        [Test]
        public void UnregisteredCancelsSearch()
        {
            var posters = new FakePosters();
            posters.Apply(ContainerRegistryChangeKind.Registered, ContainerId);

            posters.Apply(ContainerRegistryChangeKind.Unregistered, ContainerId);

            Assert.AreEqual(0, posters.SearchCount, "the open search job is cancelled");
        }

        [Test]
        public void DestroyedCancelsSearchAndLeavesNothingOpen()
        {
            var posters = new FakePosters();
            posters.Apply(ContainerRegistryChangeKind.Registered, ContainerId);

            posters.Apply(ContainerRegistryChangeKind.Destroyed, ContainerId);

            Assert.AreEqual(0, posters.SearchCount);
            Assert.AreEqual(1, posters.Posted, "destroying reposts nothing");
        }

        [Test]
        public void RegisteredThenDestroyedLeavesNoJobBehind()
        {
            var posters = new FakePosters();
            posters.Apply(ContainerRegistryChangeKind.Registered, ContainerId);
            posters.Apply(ContainerRegistryChangeKind.Destroyed, ContainerId);

            Assert.AreEqual(0, posters.SearchCount);
        }

        [Test]
        public void ReRegisterAfterUnregisterPostsExactlyOne()
        {
            var posters = new FakePosters();
            posters.Apply(ContainerRegistryChangeKind.Registered, ContainerId);
            posters.Apply(ContainerRegistryChangeKind.Unregistered, ContainerId);
            posters.Apply(ContainerRegistryChangeKind.Registered, ContainerId);

            Assert.AreEqual(1, posters.SearchCount, "one open search after the re-register");
            Assert.AreEqual(2, posters.Posted, "each registration posted exactly one job");
        }

        [Test]
        public void DuplicateRegisterKeepsOneJob()
        {
            var posters = new FakePosters();
            posters.Apply(ContainerRegistryChangeKind.Registered, ContainerId);
            posters.Apply(ContainerRegistryChangeKind.Registered, ContainerId);

            Assert.AreEqual(1, posters.SearchCount);
            Assert.AreEqual(1, posters.Posted);
        }

        [Test]
        public void ActionForEachKindMatchesTheRuntimeSwitch()
        {
            Assert.AreEqual(
                LootRouteAction.PostSearch,
                LootRouting.ActionFor(ContainerRegistryChangeKind.Registered));
            Assert.AreEqual(
                LootRouteAction.CancelSearch,
                LootRouting.ActionFor(ContainerRegistryChangeKind.Unregistered));
            Assert.AreEqual(
                LootRouteAction.CancelSearch,
                LootRouting.ActionFor(ContainerRegistryChangeKind.Destroyed));
        }

        // Models the runtime host for one change: a registered id holds at most one open search job.
        private sealed class FakePosters
        {
            private readonly HashSet<string> _search = new(StringComparer.Ordinal);

            public int SearchCount => _search.Count;

            public int Posted { get; private set; }

            public string LastTypeId { get; private set; }

            public void Apply(ContainerRegistryChangeKind kind, string containerId)
            {
                switch (LootRouting.ActionFor(kind))
                {
                    case LootRouteAction.PostSearch:
                        PostSearch(containerId);
                        break;
                    case LootRouteAction.CancelSearch:
                        _search.Remove(containerId);
                        break;
                }
            }

            private void PostSearch(string containerId)
            {
                if (_search.Add(containerId))
                {
                    Posted++;
                    LastTypeId = ScavengeJobArgs.SearchTypeId;
                }
            }
        }
    }
}
