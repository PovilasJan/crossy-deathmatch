# Composite, Flyweight and State: implementation plan

The last three patterns, each added the way the earlier ones were: first a feature that works without
the pattern, then a refactor that brings the pattern in without changing what the player sees.

| Step | Commit | Pattern | Diagram after the commit |
|---|---|---|---|
| 1 | Spectator mode, results screen, reconnecting | (none) | [`state-before.puml`](uml/state-before.puml) |
| 2 | State | State | [`state-after.puml`](uml/state-after.puml), [`screen-states.puml`](uml/screen-states.puml) |
| 3 | In-game menu | (none) | [`composite-before.puml`](uml/composite-before.puml) |
| 4 | Composite | Composite | [`composite-after.puml`](uml/composite-after.puml) |
| 5 | Particles | (none) | [`flyweight-before.puml`](uml/flyweight-before.puml) |
| 6 | Flyweight | Flyweight | [`flyweight-after.puml`](uml/flyweight-after.puml) |

**Why this order:** the menu (step 3) only opens on the screens that step 2 creates, and its Spectate
submenu uses step 1's spectator mode. The particles (step 5) get their on/off switch, the Flyweight
switch and the benchmark from the menu. Doing each feature and its pattern together means no step has
to re-refactor an earlier feature.

## Ground rules

- **One branch per pattern** (`state`, `composite`, `flyweight`), two commits on each (the feature,
  then the pattern), merged with a pull request, like the earlier pattern branches.
- **Client only.** Nothing in `CrossyDeathmatch.Server` or `CrossyDeathmatch.Shared` changes: every
  `GameState` the client gets already has what these features need. The files touched are the client's
  own (`GameClient.cs`, `MainForm.cs`, `GameView.cs`, `RoleViews.cs`) plus new files.
- **The pattern commit changes no behaviour.** Run the same checks before and after it.
- **The feature commit matches the `*-before.puml` diagram, the pattern commit the `*-after.puml` one.**
  If the code ends up different, update the diagram in the same commit.

Running locally (three clients are needed to see spectating: one Mastermind and two runners, so that
the round doesn't end when the first runner is out):

```bash
dotnet run --project src/CrossyDeathmatch.Server -- --min-players 3 --round-seconds 60
```

```bash
dotnet run --project src/CrossyDeathmatch.Client -- --name A
```

---

## Step 1: spectator mode, results screen, reconnecting (no pattern)

Branch `state`. Commit message: `Spectator mode, results screen, reconnecting`.

**What the player gets**

- **Spectator mode:** a runner who is out follows another runner still in play; Tab switches to the next
  one. Today they only get the overview.
- **Results screen:** when the round ends, the game window shows the winner, the ranking and the awards
  for 5 seconds (any key skips it), then the lobby. Today it jumps straight to the lobby.
- **Reconnecting:** if the connection drops, the lobby shows `Reconnecting (1/3)…` and the client tries
  again three times, waiting 2 seconds before each try, then gives up. A try against a stopped server
  takes about 4 seconds more to fail, so giving up takes about 18 seconds.

**Code**

- **`RoleViews.cs`**
  - New `SpectatorView : GameView` with `FollowNext(state)`, a camera on the followed runner (the next
    one in play once they're out, the overview if nobody is left) and a status box saying who is followed.
  - `RunnerView` drops its `me.Out ? Overview(state)` camera and its "You're out" hint: a runner who
    is out is shown by `SpectatorView` now.
- **New `ResultsView.cs`:** `Draw(renderer, state, screen, secondsLeft)` draws the first block of
  `state.Result` (the winner and the ranking, up to the first blank line) and the `state.Awards` table
  through `IRenderer`. It isn't a `GameView`: there is no map after the round, the server clears the lanes.
- **`GameClient.cs`**
  - `enum ClientScreen { Disconnected, Lobby, Playing, Spectating, Results, Reconnecting }` and a
    `_screen` field.
  - New members: `ShowsLobby`, the `ScreenChanged` event, `Tick()`, `ReconnectAsync()`. `Playing` is
    gone: `ShowsLobby` replaces it.
  - `HandleKey`, `HandleMouseDown`, `HandleMouseMove`, `Draw`, `Tick`, `OnState` and `OnDisconnected`
    each switch on `_screen` (this is the code step 2 replaces).
  - `JoinAsync` remembers the server address for reconnecting. Called during `Reconnecting` (the
    player pressed Connect), it switches to `Disconnected` first, and the retry loop stops when it sees
    the screen has changed.
- **`MainForm.cs`:** listens to `ScreenChanged` and shows the lobby when `_client.ShowsLobby` (instead
  of `!_client.Playing`). The frame timer calls `_client.Tick()` before `Invalidate()`: after a round
  the server stops sending states, so the 5 seconds of the results screen must be counted on the client.

**Transitions** (step 2 turns each row into code in one state class)

| From | Event | To |
|---|---|---|
| Disconnected | a state with me in it arrives | Lobby |
| Lobby | a state with `Playing` and me in it | Playing (pick `RunnerView` or `MastermindView`) |
| Playing | I'm a runner and `Out` | Spectating |
| Playing, Spectating | a state with `Playing` false | Results (start the 5 s) |
| Results | 5 s passed or a key | Lobby |
| Lobby, Playing, Spectating, Results | connection lost | Reconnecting |
| Reconnecting | connected and joined | Lobby |
| Reconnecting | third try failed, or Connect pressed | Disconnected |

**Checks**

1. Get a runner knocked out while two others are left: the camera follows a runner, Tab switches.
2. Let the round end: the results show for 5 s, then the lobby; a key skips it.
3. Stop the server while in the lobby: `Reconnecting (1/3)…`. Start it again within about 15 s: back in
   the lobby. Leave it stopped: "Could not reconnect", and Connect works again.
4. The Mastermind still goes straight from the round to the results.

---

## Step 2: State

Commit message: `State`. Open the pull request after this commit.

**Code**

- **New `ScreenStates.cs`:**
  - `ScreenState` (abstract): `ShowsLobby`, `Enter`, `OnConnect`, `OnState`, `OnDisconnected`, `Tick`, `HandleKey`,
    `HandleMouseDown`, `HandleMouseMove`, `Draw`. Every one is virtual and does nothing, so a state
    overrides only what it handles.
  - `ConnectedScreen` (abstract): `OnDisconnected` moves to `Reconnecting`. It is the "Connected"
    superstate, so that transition is written once for its four substates.
  - Concrete states: `DisconnectedScreen`, `ReconnectingScreen`, `LobbyScreen`, `PlayingScreen`,
    `SpectatingScreen`, `ResultsScreen`.
- **`GameClient.cs`** (the context)
  - Keeps `_screen : ScreenState` and passes every call to it. `SetScreen(next)` changes the screen,
    calls `next.Enter()` and raises `ScreenChanged`.
  - What the states need is `internal`: the server, the address, the name, the views, `AddMessage`.
  - The enum and all the switches are gone. Fields that belonged to one screen move into its state
    class: `_resultsUntil` to `ResultsScreen`, the role `_view` to `PlayingScreen`, the retry loop to
    `ReconnectingScreen`.
- `MainForm` doesn't change in this step.

**Checks:** the four checks of step 1 give the same result.

**Defence:** [`screen-states.puml`](uml/screen-states.puml) has 6 states (4 are required): Disconnected,
Lobby, Playing, Spectating, Results, Reconnecting. To show it live: get knocked out (Spectating), let
the round end (Results, then Lobby), stop the server (Reconnecting).

---

## Step 3: in-game menu (no pattern)

Branch `composite`, from `main` after the `state` pull request is merged. Commit message:
`In-game menu`.

**What the player gets:** F1 during a round opens an overlay menu. The server keeps running; it is not
a pause.

```
Menu
├─ Resume
├─ Graphics ▸  Wireframe [on/off]
├─ Spectate ▸  one entry per runner still in play (only while spectating)
└─ Help ▸      the controls of each role (text only)
```

Keys: ↑/↓ move (text-only lines are skipped), Enter or → opens a submenu or runs the entry, ← or
Backspace goes back, F1 or Esc closes the menu. Keyboard only.

**Code**

- **New `GameMenu.cs`:** `GameMenu`, plus `MenuEntry` with a `MenuEntryKind` (`Action`, `Toggle`,
  `Submenu`, `Label`). `GameMenu` builds the tree, keeps the path of open submenus and the selected
  row, and switches on `Kind` to activate an entry, to skip labels, to draw a row and to measure the
  panel width (this is the code step 4 replaces).
- **`ScreenStates.cs`:** `ScreenState.AllowsMenu`, true only for `PlayingScreen` and `SpectatingScreen`,
  and `ScreenState.CanFollow`, true only for `SpectatingScreen` (whether the Spectate submenu lists
  runners). Switching to a screen without the menu closes it.
- **`GameClient.cs`**
  - **Input:** F1 opens or closes the menu when `_screen.AllowsMenu`. While it is open it gets every
    key, and mouse clicks are dropped, so nothing reaches the Mastermind's abilities underneath.
  - **Drawing:** the menu is drawn last.
  - **Spectate list:** `OnState` passes the names of the runners still in play to
    `_menu.ShowRunners(...)` when `_screen.CanFollow`, and an empty list otherwise.
  - **For the menu entries:** a public `Wireframe` getter, and a new `Follow(name)` (on `GameClient` and
    `SpectatorView`).

**Checks**

1. F1 opens the menu while playing and spectating, but not in the lobby or the results.
2. Wireframe on/off from the menu does the same as F3.
3. While spectating, the Spectate submenu lists the runners in play; picking one moves the camera; a
   runner who gets knocked out disappears from the list, even with the submenu open.
4. With the menu open, WASD, 1–4, Esc and clicks don't reach the game.

---

## Step 4: Composite (safe variant)

Commit message: `Composite`. Open the pull request after this commit.

**Code**

- **`GameMenu.cs`**
  - `MenuComponent` (abstract): `Text`, `Selectable`, `Activate(menu)`, `DrawRow(...)`, `Measure(renderer)`.
  - Leaves: `MenuItem` (runs an action), `ToggleItem` (flips a setting, draws `[on]`/`[off]`),
    `MenuLabel` (not selectable).
  - `Menu` (the composite): holds `List<MenuComponent>` with `Add`, `Remove`, `GetChild`, `Count`.
    `Activate` opens it, `DrawRow` draws `Text ▸`, `Draw` draws the title and each child's row, and
    `Measure` is the widest of its children, asked recursively through every submenu. That keeps the
    panel the same width in every submenu.
  - `GameMenu` keeps `Stack<Menu>`. `MenuEntry`, `MenuEntryKind` and every `switch (Kind)` are gone.
  - `ShowRunners` now calls `Remove` for runners who are out and `Add` for new ones, instead of
    rebuilding the list. Child management is used while the game runs, not only to build the tree.
- Everything else stays as it is.

**Checks:** the four checks of step 3 give the same result.

**Defence: switching to the transparent variant (about 10 lines)**

1. In `MenuComponent`, add `virtual` `Add`, `Remove` and `GetChild` that throw
   `NotSupportedException`, and `virtual int Count => 0`.
2. In `Menu`, mark those four `override`.
3. In `GameMenu`, change `Stack<Menu>` to `Stack<MenuComponent>`, and the `Menu` parameter of `Open`,
   `Lists` and `FirstSelectable` to `MenuComponent`. `_spectate` can become a `MenuComponent` too.
4. Show the difference: `new ToggleItem(...).Add(x)` now compiles and throws when it runs. In the
   safe variant it is a compile error.

To go back, do the same in reverse. Practise both directions, and keep the transparent version on a
branch (`composite-transparent`) as a backup.

---

## Step 5: particles (no pattern)

Branch `flyweight`, from `main` after the `composite` pull request is merged. Commit message:
`Particles`.

**What the player gets**

| Event | How the client spots it (previous state compared with the new one) | Particles |
|---|---|---|
| Someone hops | a runner's `X` or `Lane` changed | dust, 6 |
| A coin is picked up | a lane has one coin fewer | sparkles, 12 |
| A runner loses a life | `Lives` went down | feathers, 30 |
| A boulder lands | a boulder at the same lane and column went from not `Landed` to `Landed` | debris, 20 |

Obstacles have no id, but boulders don't move, so lane and column identify them. Rain splashes are an
optional extra.

**Code**

- **New `Particles.cs`:** `ParticleSystem` (`Emit`, `EmitFor(previous, current)`, `Update`, `Draw`,
  `Enabled`, `Count`), `Particle`, `ParticleKind`, `ParticleShape`.
  - `Create(kind, ...)` switches on the kind and builds a new 16-colour fade and 16-step size curve for
    every particle, along with that kind's lifetime, gravity, drag and shape.
  - This is the naive version on purpose: it is what the measurements in step 6 compare against.
- **`GameClient.cs`**
  - `OnState` keeps the previous state and calls `EmitFor`.
  - `Tick` calls `Update` with the real elapsed time, every frame, not on every 20 Hz state.
  - The views get `Particles` set.
- **`GameView.cs`:** one call draws the particles after the runners and before the name tags. Particles
  are kept in world coordinates (column, lane), so they move with the camera.
- **`GameMenu.cs`:** Graphics ▸ Particles [on/off].

**Checks:** each of the four effects appears where expected, follows the camera, and stops when switched
off.

---

## Step 6: Flyweight, with measurements

Commit message: `Flyweight`. Open the pull request after this commit.

**Code**

- **`Particles.cs`**
  - `ParticleType` (the flyweight): the colour fade, size curve, lifetime, gravity, drag and shape,
    read-only. `ColorAt(t)`, `SizeAt(t)`, and `Draw(renderer, cell, age)`, which gets the extrinsic
    state passed in.
  - `ParticleTypeFactory` (the flyweight factory): `Get(kind)` returns the one cached type per kind.
    `UseFlyweight = false` builds a new type on every call, which is the step 5 behaviour.
    `Created` counts the types made.
  - `Particle` keeps only `Type`, `X`, `Lane`, `VelocityX`, `VelocityY` and `Age`.
  - `ParticleSystem` asks the factory for the type and draws with `p.Type.Draw(...)`.
- **New `ParticleBenchmark.cs`:** `Run(count)` measures both modes and returns one `Measurement` each;
  `Save` writes the table next to the client exe.
- **`GameMenu.cs`:** Graphics ▸ Flyweight [on/off], Graphics ▸ Particle stats [on/off], and a Benchmark
  submenu: its Run line measures, then shows one line per mode under it (old results are removed, new
  ones added) and saves the table as `particle-benchmark.md` next to the client exe.
- **`GameView.cs`:** the stats box: particles alive, the `ParticleType` objects they point to
  (`ParticleSystem.TypesInUse`), managed memory (`GC.GetTotalMemory(false)`), gen-0 collections.
- Optional: `--flyweight false` in `MainForm.Main`, like the server's `--deep-copy`.

**How the benchmark measures**

1. Build in Release:

   ```bash
   dotnet run -c Release --project src/CrossyDeathmatch.Client
   ```

2. Warm up by running both modes once at the full size, so JIT compiling isn't measured. A 1,000-particle
   warm-up wasn't enough: the first real run came out up to three times slower.
3. For each mode:
   - Run `GC.Collect()` and `GC.WaitForPendingFinalizers()`, then record `GC.GetTotalMemory(true)` and
     `GC.CollectionCount(0)`.
   - Create 100,000 particles of all four kinds, with a `Stopwatch` around it.
   - Run 30 updates of 1/200 s, with a `Stopwatch` around them. That is 0.15 s in all, shorter than any
     particle lives, so none are removed before the memory is measured.
   - Record `GC.GetTotalMemory(true)` again while the particles are still alive (`GC.KeepAlive`).
4. The client is a `WinExe`, so `Console.WriteLine` shows nothing. The results go on screen and into
   the file.

**Table for the report** (fill in with the measured numbers)

| Mode | Particles | `ParticleType` objects | Memory (MB) | Create (ms) | 30 updates (ms) | Gen-0 GCs |
|---|---|---|---|---|---|---|
| Flyweight | 100,000 | 4 | | | | |
| No flyweight | 100,000 | 100,000 | | | | |

**What to expect:** roughly 0.5 KB per particle less, so the memory column should differ several times
over. Creating should be faster, with fewer gen-0 collections, because no arrays are allocated per
particle. Frame time while playing may barely change, because drawing dominates. Say so in the defence
rather than be surprised by it.

**Defence, live:**

1. Turn on Particle stats.
2. Hop around: `ParticleType` objects stays at 4.
3. Switch Flyweight off: it climbs with every particle.
4. Run the benchmark and show the table.

---

## After each pattern

- **README:** add F1 (menu) and Tab (next runner while spectating) to the controls table.
- **Full class diagram:** regenerate it with `python docs/uml/cs2puml.py`, then check it with
  `python docs/uml/csoutline.py --diff`. The generated `class-diagram.puml` is already behind the code
  (it has no `GameClient`), so regenerating also brings in other people's changes.

## Things to watch

- **Spectating needs two runners still in play.** With one, the round ends as soon as they're out.
- **The menu's list can change while it is open.** A runner can be knocked out with the Spectate submenu
  open, so keep the selected row within the list.
- **Results timing:** the results screen must count its 5 seconds in `Tick`, because no states arrive
  after the round.
- **Reconnecting mid-round fails:** the server refuses joins during a round ("A round is in progress"),
  so reconnecting only gets back in once it ends. Mention it if you demo reconnecting.
- **The benchmark blocks the window** for a second or two while it runs. That's fine for a demo.
