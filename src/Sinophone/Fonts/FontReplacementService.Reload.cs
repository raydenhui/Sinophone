using Action = System.Action;

using FFXIVClientStructs.FFXIV.Client.UI;

using ClientFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace Sinophone.Fonts;

public sealed unsafe partial class FontReplacementService
{
    /// <summary>
    /// Activates the currently configured pack (or clears routing for Original) and dispatches a
    /// live font reload via <c>AtkModule</c> vfunc <see cref="FontReloadVTableIndex"/> on the
    /// framework thread.
    /// </summary>
    public bool ApplyAndReload(bool enabled)
    {
        if (IsDisposed)
            return false;

        _requested = enabled;
        _cachedExistenceVersion = -1;
        if (PenumbraSuppliesFonts())
        {
            if (!_configuration.PenumbraSuppliesFonts)
            {
                _configuration.PenumbraSuppliesFonts = true;
                PersistConfiguration();
            }

            _registry.ClearActiveRoutes();
            _loggedRedirects.Clear();
            var hadApplied = Volatile.Read(ref _appliedPackId).Length > 0 || Volatile.Read(ref _servedAnyFont);
            Volatile.Write(ref _appliedPackId, string.Empty);
            Volatile.Write(ref _activePackId, string.Empty);
            const string penumbraMsg = "Penumbra already replaces the game font. The built-in font is off.";
            if (hadApplied)
            {
                ReloadGameFontsAsync(
                    targetAppliedPackId: string.Empty,
                    restoringOriginal: true,
                    packName: null,
                    activeFileCount: 0,
                    statusOverride: penumbraMsg,
                    allowWhenPenumbraActive: true);
            }
            else
            {
                SetStatus(penumbraMsg);
            }

            return false;
        }

        var id = ActivePackId;
        if (!enabled || id.Length == 0)
        {
            var needsReload = Volatile.Read(ref _appliedPackId).Length > 0 || Volatile.Read(ref _servedAnyFont);
            if (!needsReload)
            {
                _registry.ClearActiveRoutes();
                _loggedRedirects.Clear();
                Volatile.Write(ref _activePackId, string.Empty);
                Volatile.Write(ref _appliedPackId, string.Empty);
                SetStatus(enabled
                    ? "The game's original font is selected."
                    : "The built-in font replacement is off.");
                return true;
            }

            SetStatus("Reloading the game's original font...");
            return ReloadGameFontsAsync(
                targetAppliedPackId: string.Empty,
                restoringOriginal: true,
                packName: null,
                activeFileCount: 0,
                prepareRoutes: () =>
                {
                    _registry.ClearActiveRoutes();
                    _loggedRedirects.Clear();
                    Volatile.Write(ref _activePackId, string.Empty);
                });
        }

        if (!TryPreparePackPaths(id, out var name, out var localPaths, out var failureStatus))
        {
            _registry.ClearActiveRoutes();
            Volatile.Write(ref _activePackId, string.Empty);
            SetStatus(failureStatus!);
            return false;
        }

        if (!InstallHooks(out var hookError))
        {
            SetStatus(hookError);
            _log.Warning("Font pack could not be installed: {Reason}", hookError);
            return false;
        }

        var redirectPaths = FontPackFiles.WithLobbyFallback(localPaths!, out var aliasedLobby);
        SetStatus($"Reloading {name} ({redirectPaths.Count} files)...");

        // Only swap routes and commit _appliedPackId inside the framework-thread reload after the
        // guard passes so a guarded or failed reload leaves routing and pending state intact.
        return ReloadGameFontsAsync(
            targetAppliedPackId: id,
            restoringOriginal: false,
            packName: name,
            activeFileCount: redirectPaths.Count,
            prepareRoutes: () =>
            {
                var count = _registry.Activate(id, redirectPaths);
                _loggedRedirects.Clear();
                Volatile.Write(ref _activePackId, id);
                ArmPenumbraWatch();
                LogPackDetails(name!, localPaths!, count, aliasedLobby);
            });
    }


    private bool ReloadGameFontsAsync(
        string targetAppliedPackId,
        bool restoringOriginal,
        string? packName,
        int activeFileCount,
        string? statusOverride = null,
        Action? prepareRoutes = null,
        bool allowWhenPenumbraActive = false)
    {
        if (Interlocked.CompareExchange(ref _reloading, 1, 0) != 0)
        {
            _log.Debug("Font: skipped duplicate reload while a font reload is already pending.");
            return false;
        }

        void ExecuteOnFrameworkThread()
        {
            try
            {
                FontReloadGuardResult guard;
                RaptureAtkModule* raptureAtk = null;
                if (_evaluateReloadGuardOverride is not null)
                {
                    guard = _evaluateReloadGuardOverride();
                    if (allowWhenPenumbraActive && guard == FontReloadGuardResult.PenumbraActive)
                        guard = FontReloadGuardResult.Allowed;
                }
                else
                {
                    var framework = ClientFramework.Instance();
                    var uiModule = framework is null ? null : framework->GetUIModule();
                    raptureAtk = uiModule is null ? null : uiModule->GetRaptureAtkModule();
                    var penumbra = !allowWhenPenumbraActive && PenumbraSuppliesFonts();
                    var isReady = raptureAtk is not null && raptureAtk->AtkModule.IsUIReady();

                    guard = FontReloadPolicy.EvaluateGuard(
                        IsDisposed,
                        _framework.IsFrameworkUnloading,
                        penumbra,
                        reloadInProgress: false,
                        hasAtkModule: raptureAtk is not null,
                        isUiReady: isReady);
                }

                if (guard != FontReloadGuardResult.Allowed)
                {
                    if (guard == FontReloadGuardResult.PenumbraActive && !_configuration.PenumbraSuppliesFonts)
                    {
                        _configuration.PenumbraSuppliesFonts = true;
                        PersistConfiguration();
                    }

                    _log.Warning("Font: skipped hot-reload because guard reported {Guard}.", guard);
                    SetStatus(statusOverride ?? "Could not reload the game font right now; restart the game to apply.");
                    return;
                }

                prepareRoutes?.Invoke();

                if (_performFontReloadOverride is not null)
                {
                    _performFontReloadOverride();
                }
                else
                {
                    var stage = AtkStage.Instance();
                    var fontManager = stage is null ? null : stage->AtkFontManager;
                    var setupBefore = fontManager is null ? 0u : fontManager->SetupState;
                    var countBefore = fontManager is null ? 0 : fontManager->FontCount;

                    _log.Info(
                        "Font: invoking AtkModule reload slot {Slot} (scene={Scene}, setupStateBefore={SetupBefore}, fontsBefore={CountBefore}).",
                        FontReloadVTableIndex,
                        raptureAtk->UIScene,
                        setupBefore,
                        countBefore);

                    var reload = ((delegate* unmanaged<AtkModule*, bool, bool, void>*)
                        raptureAtk->AtkModule.VirtualTable)[FontReloadVTableIndex];
                    reload(&raptureAtk->AtkModule, false, true);

                    var setupAfter = fontManager is null ? 0u : fontManager->SetupState;
                    var countAfter = fontManager is null ? 0 : fontManager->FontCount;
                    _log.Info(
                        "Font: reload call finished (setupStateAfter={SetupAfter}, fontsAfter={CountAfter}).",
                        setupAfter,
                        countAfter);
                }

                Volatile.Write(ref _appliedPackId, targetAppliedPackId);
                _cachedExistenceVersion = -1;

                SetStatus(statusOverride ?? (restoringOriginal
                    ? "The game's original font is active."
                    : $"Active: {activeFileCount} files from {packName} (reloaded)."));

                try
                {
                    _onFontReloaded?.Invoke();
                }
                catch (Exception ex)
                {
                    _log.Warning(ex, "Font: post-reload UI refresh failed.");
                }
            }
            catch (Exception ex)
            {
                _log.Warning(ex, "Font: AtkModule font reload threw an exception.");
                SetStatus("Font reload failed. Restart the game to apply.");
            }
            finally
            {
                Volatile.Write(ref _reloading, 0);
            }
        }

        try
        {
            if (_runOnFrameworkThreadOverride is not null)
            {
                if (!_runOnFrameworkThreadOverride(ExecuteOnFrameworkThread))
                {
                    Volatile.Write(ref _reloading, 0);
                    SetStatus("Could not schedule font reload. Restart the game to apply.");
                    return false;
                }

                return true;
            }

            _ = _framework.RunOnFrameworkThread(ExecuteOnFrameworkThread);
            return true;
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _reloading, 0);
            _log.Warning(ex, "Font: could not schedule framework thread reload.");
            SetStatus("Could not schedule font reload. Restart the game to apply.");
            return false;
        }
    }

}
