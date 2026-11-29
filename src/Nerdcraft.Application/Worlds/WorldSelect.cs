// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Numerics;

using Nerdcraft.Application.Input;
using Nerdcraft.Application.Ports;
using Nerdcraft.Application.Rendering;
using Nerdcraft.Application.Title;
using Nerdcraft.Application.Ui;

namespace Nerdcraft.Application.Worlds;

/// <summary>The world the player chose to play.</summary>
/// <param name="Id">The world's id in the <see cref="IWorldCatalog"/>.</param>
/// <param name="Seed">The world's terrain seed.</param>
public sealed record WorldChoice(string Id, int Seed);

/// <summary>
/// The title and world selection screen: the player picks, creates, renames or deletes a world. The host calls <see cref="Update"/> and then
/// <see cref="Render"/> each frame, on the thread that draws, until <see cref="Chosen"/> or <see cref="ExitRequested"/> is set.
/// Catalog work is only started and polled, so neither call waits for it.
/// </summary>
public sealed class WorldSelect : IAsyncDisposable
{
    private const int MaxSeedLength = 32;

    // Without a scene nothing is drawn behind the screen, so any camera will do, with the fog too far off to matter.
    private static readonly CameraView Camera = new(Vector3.Zero, -Vector3.UnitZ, Vector3.UnitY, 70f, 0.1f, 100f);
    private static readonly DistanceFog NoFog = new(1000f, 2000f);

    private readonly IWorldCatalog _catalog;
    private readonly Random _random;
    private readonly string _version;
    private readonly TitleScene? _scene;
    private readonly string _quote;
    private float _seconds;
    private WorldSelectModel _model = new(WorldSelectPage.List, []);
    private Vector2 _screenSize;
    private Vector2 _pointer;

    // A running catalog call. Its result is the change to make on the drawing thread once it has finished.
    private Task<Func<WorldSelectModel, WorldSelectModel>>? _running;

    /// <summary>Starts on the list page and begins listing the worlds.</summary>
    /// <param name="catalog">The saved worlds.</param>
    /// <param name="random">The source of random seeds, and of the title quote, which stays the same while the screen lives.</param>
    /// <param name="version">The version text shown in a corner.</param>
    /// <param name="scene">The landscape behind the screen, or <see langword="null"/> for a plain sky. The caller owns it.</param>
    public WorldSelect(IWorldCatalog catalog, Random random, string version, TitleScene? scene = null)
    {
        _catalog = catalog;
        _random = random;
        _version = version;
        _scene = scene;
        _quote = Splashes.All[random.Next(Splashes.All.Count)];
        Start("Loading worlds...", () => ChangeAndListAsync(null));
    }

    /// <summary>
    /// The world to play, or <see langword="null"/> while the player has not chosen one. While it is set the screen says the world is
    /// opening and ignores input; a host that cannot open it calls <see cref="Fail"/>.
    /// </summary>
    public WorldChoice? Chosen { get; private set; }

    /// <summary>True once the player chose Quit. The host should then stop its loop.</summary>
    public bool ExitRequested { get; private set; }

    /// <summary>What <see cref="Render"/> draws, laid out for the window size and pointer of the last <see cref="Update"/>.</summary>
    public MenuView View
    {
        get
        {
            MenuView page = WorldSelectMenu.Layout(_model, _screenSize, _pointer).View;
            return page with { Labels = [.. TitleScreen.Layout(_screenSize, _quote, _seconds, _version), .. page.Labels] };
        }
    }

    /// <summary>Advances the quote's pulse and the scene, takes in finished catalog work, then this frame's input.</summary>
    /// <param name="input">
    /// This frame's input. A <see cref="InputState.Click"/> acts on the button under <see cref="InputState.Pointer"/>,
    /// <see cref="InputState.TypedText"/> and <see cref="InputState.Backspace"/> edit the focused text field, and
    /// <see cref="InputState.TogglePause"/> goes back to the list. Nothing else is used besides <see cref="InputState.ScreenSize"/>.
    /// Input is ignored while the screen is busy.
    /// </param>
    /// <param name="deltaSeconds">Time since the previous frame, in seconds.</param>
    /// <remarks>
    /// A catalog call that failed with an error other than the storage errors <see cref="IWorldCatalog"/> lists is rethrown here.
    /// </remarks>
    public void Update(InputState input, float deltaSeconds)
    {
        _seconds += deltaSeconds;
        _scene?.Update(deltaSeconds);
        _screenSize = input.ScreenSize;
        _pointer = input.Pointer;
        if (_running is { IsCompleted: true } finished)
        {
            _running = null;

            // The task has finished, so this cannot block.
            Func<WorldSelectModel, WorldSelectModel> change = finished.GetAwaiter().GetResult();
            _model = change(_model with { Busy = false, Note = null });
        }

        if (_model.Busy)
        {
            return;
        }

        if (input.TogglePause)
        {
            ShowList();
        }
        else if (input.Click)
        {
            Click();
        }
        else
        {
            Type(input.TypedText, input.Backspace);
        }
    }

    /// <summary>Draws one frame: the scene, or a plain sky without one, and the screen over it.</summary>
    /// <param name="renderer">The renderer; call on its thread. A scene must not have been closed.</param>
    public void Render(IRenderer renderer)
    {
        if (_scene is null)
        {
            renderer.BeginFrame(Camera, NerdcraftGame.SkyColor, NoFog);
        }
        else
        {
            _scene.Draw(renderer);
        }

        renderer.EndFrame(null, null, View);
    }

    /// <summary>Drops the choice and returns to the list with <paramref name="message"/> shown, listing the worlds again.</summary>
    /// <param name="message">Why the chosen world could not be played.</param>
    public void Fail(string message)
    {
        Chosen = null;
        ShowList();
        Start("Loading worlds...", () => ChangeAndListAsync(null, message));
    }

    /// <summary>Waits for any running catalog call, so a rename or deletion is not cut off when the game exits. Its result is dropped.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_running is { } running)
        {
            _running = null;
            await running;
        }
    }

    private void Click()
    {
        WorldSelectLayout layout = WorldSelectMenu.Layout(_model, _screenSize, _pointer);
        for (int i = 0; i < layout.Actions.Count; i++)
        {
            if (layout.View.Buttons[i].Bounds.Contains(_pointer))
            {
                Apply(layout.Actions[i]);
                return;
            }
        }
    }

    private void Apply(WorldSelectAction action)
    {
        switch (action.Command)
        {
            case WorldSelectCommand.Play when action.World is { } world:
                Chosen = new WorldChoice(world.Id, world.Seed);
                _model = Opening(_model);
                break;
            case WorldSelectCommand.OpenRename when action.World is { } world:
                _model = _model with
                {
                    Page = WorldSelectPage.Rename,
                    Target = world,
                    Name = world.Name,
                    Focus = WorldSelectField.Name,
                    Note = null,
                };
                break;
            case WorldSelectCommand.OpenDelete when action.World is { } world:
                _model = _model with { Page = WorldSelectPage.ConfirmDelete, Target = world, Note = null };
                break;
            case WorldSelectCommand.OpenCreate:
                _model = _model with
                {
                    Page = WorldSelectPage.Create,
                    Name = string.Empty,
                    Seed = string.Empty,
                    Focus = WorldSelectField.Name,
                    Note = null,
                };
                break;
            case WorldSelectCommand.PreviousWorlds:
                _model = _model with { FirstRow = _model.FirstRow - WorldSelectMenu.RowsPerPage };
                break;
            case WorldSelectCommand.NextWorlds:
                _model = _model with { FirstRow = _model.FirstRow + WorldSelectMenu.RowsPerPage };
                break;
            case WorldSelectCommand.Quit:
                ExitRequested = true;
                break;
            case WorldSelectCommand.FocusName:
                _model = _model with { Focus = WorldSelectField.Name };
                break;
            case WorldSelectCommand.FocusSeed:
                _model = _model with { Focus = WorldSelectField.Seed };
                break;
            case WorldSelectCommand.RandomSeed:
                _model = _model with { Seed = WorldSeeds.Next(_random).ToString(CultureInfo.InvariantCulture) };
                break;
            case WorldSelectCommand.Create when WorldNames.Normalize(_model.Name) is { } name:
                int seed = WorldSeeds.Parse(_model.Seed, _random);
                Start("Creating world...", () => CreateAsync(name, seed));
                break;
            case WorldSelectCommand.SaveName when _model.Target is { } target && WorldNames.Normalize(_model.Name) is { } name:
                ShowList();
                Start("Renaming world...", () => ChangeAndListAsync(() => _catalog.RenameAsync(target.Id, name, CancellationToken.None)));
                break;
            case WorldSelectCommand.Delete when _model.Target is { } target:
                ShowList();
                Start("Deleting world...", () => ChangeAndListAsync(() => _catalog.DeleteAsync(target.Id, CancellationToken.None)));
                break;
            case WorldSelectCommand.Cancel:
                ShowList();
                break;
            case WorldSelectCommand.Retry:
                Start("Loading worlds...", () => ChangeAndListAsync(null));
                break;
        }
    }

    private void Type(string? typed, bool backspace)
    {
        if (_model.Page is not (WorldSelectPage.Create or WorldSelectPage.Rename) || (!backspace && string.IsNullOrEmpty(typed)))
        {
            return;
        }

        bool isName = _model.Focus == WorldSelectField.Name;
        string text = isName ? _model.Name : _model.Seed;
        if (backspace && text.Length > 0)
        {
            text = text[..^1];
        }

        int limit = isName ? WorldNames.MaxLength : MaxSeedLength;
        foreach (char character in typed ?? string.Empty)
        {
            // Surrogates are left out so Backspace never splits a pair.
            if (text.Length < limit && !char.IsControl(character) && !char.IsSurrogate(character))
            {
                text += character;
            }
        }

        _model = isName ? _model with { Name = text } : _model with { Seed = text };
    }

    private void ShowList() => _model = _model with { Page = WorldSelectPage.List, Target = null, Note = null };

    private static WorldSelectModel Opening(WorldSelectModel model) => model with { Busy = true, Note = "Opening world..." };

    private void Start(string note, Func<Task<Func<WorldSelectModel, WorldSelectModel>>> work)
    {
        _model = _model with { Busy = true, Note = note };
        _running = work();
    }

    // On failure the player stays on the create page with what they typed.
    private async Task<Func<WorldSelectModel, WorldSelectModel>> CreateAsync(string name, int seed)
    {
        try
        {
            string id = await _catalog.CreateAsync(name, seed, CancellationToken.None).ConfigureAwait(false);
            return model =>
            {
                Chosen = new WorldChoice(id, seed);
                return Opening(model);
            };
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            return model => model with { Note = exception.Message };
        }
    }

    // Lists even after a failed change, so the list shows what storage holds now. The first failure is the one shown.
    private async Task<Func<WorldSelectModel, WorldSelectModel>> ChangeAndListAsync(Func<Task>? change, string? error = null)
    {
        try
        {
            if (change is not null)
            {
                await change().ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            error ??= exception.Message;
        }

        IReadOnlyList<WorldSummary>? worlds = null;
        try
        {
            worlds = await _catalog.ListAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            error ??= exception.Message;
        }

        return model =>
        {
            IReadOnlyList<WorldSummary> shown = worlds ?? model.Worlds;
            int lastPage = Math.Max(0, shown.Count - 1) / WorldSelectMenu.RowsPerPage * WorldSelectMenu.RowsPerPage;
            return model with { Worlds = shown, FirstRow = Math.Min(model.FirstRow, lastPage), Note = error, ListFailed = worlds is null };
        };
    }

    private static bool IsStorageError(Exception exception)
        => exception is IOException or InvalidDataException or UnauthorizedAccessException;
}
