// C3 composition root: one engine-free world per board (catalog, book, stations, bills, handlers).
// The gameplay host creates it on BoardReady, restores it from save, and registers both handlers.
using System;
using System.Collections.Generic;
using Zombera.Core;
using Zombera.Jobs;

namespace Zombera.Crafting
{
    /// <summary>Everything a crafting world owns that must survive a save. Plain fields only.</summary>
    [Serializable]
    public sealed class CraftingWorldState
    {
        public CraftBillBookState bills = new CraftBillBookState();
        public List<string> knownRecipes = new List<string>();
        // Owner ids are never reused: a stale owner key must not rebind a different bill.
        public long nextOwnerId = 1L;
        // C6 additive fields: deployed traps and salvaged house props. Plain lists keep JsonUtility happy.
        public TrapFieldState traps = new TrapFieldState();
        public PropSalvageState salvagedProps = new PropSalvageState();
    }

    /// <summary>
    ///     Owns the recipe book, station registry, bill ledger/book and the two board handlers. All of it
    ///     runs offline against the real <see cref="JobBoard"/>; the host supplies the per-worker seams.
    /// </summary>
    public sealed class CraftingWorld
    {
        private readonly JobBoard _board;
        private readonly RecipeCatalog _catalog;
        private readonly RecipeBook _recipes;
        private readonly StationRegistry _stations;
        private readonly BillLedger _ledger;
        private readonly CraftBillBook _bills;
        private readonly CraftBoardHandler _craft;
        private readonly CraftBoardHandler _cook;
        private readonly TrapField _traps = new TrapField();
        private readonly PropSalvageLedger _salvagedProps = new PropSalvageLedger();

        public CraftingWorld(
            JobBoard board,
            RecipeCatalog catalog,
            Func<IJobWorker, ICraftStores> storesFor,
            Func<IJobWorker, IToolProvider> toolsFor,
            IRandomSource random,
            Func<IJobWorker, int> crafterLevel = null,
            Func<string, bool> outputDefinitionExists = null)
            : this(board, catalog, storesFor, toolsFor, random,
                AdaptLevelHook(crafterLevel), outputDefinitionExists)
        {
        }

        private static Func<IJobWorker, string, int> AdaptLevelHook(Func<IJobWorker, int> constant)
        {
            return constant == null ? null : (worker, _) => constant(worker);
        }

        /// <summary>Recipe-aware level seam: each recipe reads only its own skill key.</summary>
        public CraftingWorld(
            JobBoard board,
            RecipeCatalog catalog,
            Func<IJobWorker, ICraftStores> storesFor,
            Func<IJobWorker, IToolProvider> toolsFor,
            IRandomSource random,
            Func<IJobWorker, string, int> crafterLevel,
            Func<string, bool> outputDefinitionExists = null)
            : this(board, catalog, storesFor, toolsFor, random, crafterLevel, outputDefinitionExists, null)
        {
        }

        /// <summary>
        ///     C4: a persistent <see cref="StationRegistry"/> owned by the gameplay host and shared by every
        ///     world, so built/found station hosts that live in the world scene do not repopulate per board.
        ///     Null keeps the C2/C3 behaviour and the world creates its own registry (tests stay unchanged).
        /// </summary>
        public CraftingWorld(
            JobBoard board,
            RecipeCatalog catalog,
            Func<IJobWorker, ICraftStores> storesFor,
            Func<IJobWorker, IToolProvider> toolsFor,
            IRandomSource random,
            Func<IJobWorker, string, int> crafterLevel,
            Func<string, bool> outputDefinitionExists,
            StationRegistry stations)
        {
            _board = board ?? throw new ArgumentNullException(nameof(board));
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            if (storesFor == null)
            {
                throw new ArgumentNullException(nameof(storesFor));
            }

            if (toolsFor == null)
            {
                throw new ArgumentNullException(nameof(toolsFor));
            }

            if (random == null)
            {
                throw new ArgumentNullException(nameof(random));
            }

            _recipes = new RecipeBook();
            _recipes.LearnStarters(catalog);
            _stations = stations ?? new StationRegistry();
            _ledger = new BillLedger();
            _bills = new CraftBillBook(catalog, _ledger, _stations, board, outputDefinitionExists);
            _craft = new CraftBoardHandler(
                CraftBillBook.CraftTypeId, _bills, storesFor, toolsFor, random, crafterLevel);
            _cook = new CraftBoardHandler(
                CraftBillBook.CookTypeId, _bills, storesFor, toolsFor, random, crafterLevel);
        }

        public JobBoard Board
        {
            get { return _board; }
        }

        public RecipeCatalog Catalog
        {
            get { return _catalog; }
        }

        public RecipeBook Recipes
        {
            get { return _recipes; }
        }

        public StationRegistry Stations
        {
            get { return _stations; }
        }

        public BillLedger Ledger
        {
            get { return _ledger; }
        }

        public CraftBillBook Bills
        {
            get { return _bills; }
        }

        public CraftBoardHandler CraftHandler
        {
            get { return _craft; }
        }

        public CraftBoardHandler CookHandler
        {
            get { return _cook; }
        }

        /// <summary>C6: deployed traps, saved with the world and respawned by the gameplay host.</summary>
        public TrapField Traps
        {
            get { return _traps; }
        }

        /// <summary>C6: (houseKey, propIndex) set; a salvaged prop stays gone after a reload.</summary>
        public PropSalvageLedger SalvagedProps
        {
            get { return _salvagedProps; }
        }

        public CraftingWorldState Capture()
        {
            return new CraftingWorldState
            {
                bills = _bills.Capture(),
                knownRecipes = _recipes.ToSaveState(),
                nextOwnerId = _bills.NextOwnerId,
                traps = _traps.Capture(),
                salvagedProps = _salvagedProps.Capture()
            };
        }

        /// <summary>Loads bills/ledger/book without posting; call <see cref="Rebind"/> next.</summary>
        public void Load(CraftingWorldState state)
        {
            if (state == null)
            {
                state = new CraftingWorldState();
            }

            _bills.LoadState(state.bills);
            // A missing/zero field must not rewind the id counter below the ids LoadState just saw.
            if (state.nextOwnerId > 1L)
            {
                _bills.NextOwnerId = state.nextOwnerId;
            }

            _recipes.LoadState(state.knownRecipes);
            _traps.Load(state.traps);
            _salvagedProps.Load(state.salvagedProps);
        }

        /// <summary>Re-posts every open bill so the board returns the saved JobId.</summary>
        public void Rebind()
        {
            _bills.Rebind(_board);
        }
    }
}
