using Microsoft.Extensions.Logging;

namespace Ducky.Blazor;

// Ducky.Blazor log events (SPEC §9): EventIds 2000-2999, types and keys only, never values. Assigned by SPEC §6.3 and §11
// (the source of truth); M5-02 uses 2000, M5-03 (SubscriptionCore) 2001-2003, M6-02 2030-2033 (the envelope reader).
// #368 takes 2004, not assigned by SPEC: a component's Watch callback, selector, comparer or re-render that failed (SPEC §11.1).
// 2010 (a seed that is not an envelope) is NOT assigned by SPEC: M6-04 took it pending an owner note so §11.4 assigns it.
// M6-06 uses 2022 (§11.4) and 2025, which SPEC does not assign either (the browser seed restore skipped after an abort or a dispose).
// M6-05 uses 2014 and 2021 (§11.4) and takes, on the same terms, 2011 (the include predicate's Debug log, which §11.4
// leaves unnumbered) and 2012 (a seed write that failed, which §11.4 doesn't name).
// M6-09 uses 2023 (§11.5: a stored value above MaxPayloadBytes) and takes 2026, not assigned by SPEC, for the per-key
// Warning of a failed pull (§11.5 step 4: "a failed pull is caught per key", which §11.5 leaves unnumbered).
// M6-11 uses 2024 (§6.3: a telemetry listener threw, Ducky.Blazor's twin of Ducky's 1017).
// M6-08 uses 2041, not assigned by SPEC either: §11.5 step 6 says only "discard and log" for a result whose claim is lost.
// M6-12 takes 2040, not assigned by SPEC, for the Debug log of a clear that skips a key it can't name (§11.5 ClearPersistedState).
// M6-13b takes 2015, not assigned by SPEC: §11.4 says only "dropped with a Debug log" for a version-skewed seed key.
// M12-01 uses 2020 (§11.6: Server storage inert in the browser) and takes 2027, not assigned by SPEC, for the Info log of a
// null scope (§11.6: "Info log once").
// M12-03 takes 2042 and 2043, not assigned by SPEC: the Error log of a failed scope switch (§11.6: "Error log, and
// HydrationFailed") and of an AuthenticationStateProvider that can't be resolved (§6.10: a hand-off callback never throws).
// M12-03c takes 2045, not assigned by SPEC: §11.6's Debug log of a re-asserted scope (a circuit reconnect, absorbed).
// M7-02 takes 2050-2053, not assigned by SPEC: §11.7's Debug log of an ignored key, a notification that failed, a
// watchStorage registration that failed, and an unwatchStorage at dispose that failed.
// M8-02 takes 2060-2064, not assigned by SPEC: §11.8's Warnings of a connect that timed out or failed, an absent extension
// and a failed send, §11.7's Debug log of an unknown (pruned) id (all four leave DevTools inert), and a Warning for a
// devtoolsDisconnect at dispose that failed.
// M8-03 takes 2065 and 2066, not assigned by SPEC: §11.8's Debug logs of an ignored inbound message and of a jump to an
// index the history no longer holds.
// M8-03b uses 2023 (§11.8: an inbound DevTools message above MaxPayloadBytes), declared in DevToolsMiddleware.Pull.cs
// (SYSLIB1006 forbids a second 2023 here); an unpullable large message reuses 2065.
internal static partial class Log
{
    [LoggerMessage(EventId = 2000, Level = LogLevel.Debug, Message = "JS interop call '{Identifier}' interrupted: circuit disconnected or interop timed out")]
    internal static partial void InteropInterrupted(SafeLogger logger, Exception exception, string identifier);

    [LoggerMessage(EventId = 2001, Level = LogLevel.Warning, Message = "Scheduling a component's change check on its renderer failed; the next commit schedules it again")]
    internal static partial void ScheduleFailed(SafeLogger logger, Exception exception);

    [LoggerMessage(EventId = 2002, Level = LogLevel.Warning, Message = "A component's change check failed; the component re-renders so that its render surfaces the error")]
    internal static partial void EvaluateFailed(SafeLogger logger, Exception exception);

    [LoggerMessage(EventId = 2003, Level = LogLevel.Warning, Message = "Requesting a component's re-render after a change failed; the next commit checks it again")]
    internal static partial void RenderRequestFailed(SafeLogger logger, Exception exception);

    [LoggerMessage(EventId = 2004, Level = LogLevel.Warning, Message = "A component's Watch callback, its selector or comparer, or the re-render after it failed; later changes still call it back")]
    internal static partial void WatchFailed(SafeLogger logger, Exception exception);

    [LoggerMessage(EventId = 2010, Level = LogLevel.Warning, Message = "The prerender seed is not a seed envelope; nothing was restored from it")]
    internal static partial void UnreadableSeed(SafeLogger logger, Exception? exception);

    [LoggerMessage(EventId = 2011, Level = LogLevel.Debug, Message = "Slice '{Key}' was left out of the prerender seed: its include predicate is false for the current state")]
    internal static partial void SeedSliceExcluded(SafeLogger logger, string key);

    [LoggerMessage(EventId = 2012, Level = LogLevel.Warning, Message = "The prerender seed could not be written: no seed was persisted, and the interactive side loads again")]
    internal static partial void SeedWriteFailed(SafeLogger logger, Exception exception);

    [LoggerMessage(EventId = 2014, Level = LogLevel.Warning, Message = "The store was not idle within PrerenderIdleTimeout ({Timeout}): no prerender seed was persisted, and the interactive side loads again")]
    internal static partial void SeedIdleTimeout(SafeLogger logger, TimeSpan timeout);

    [LoggerMessage(EventId = 2015, Level = LogLevel.Debug, Message = "Slice '{Key}' was left out of the seed restore: the seed records another PersistOptions.Version for it, or none; storage, read through its migrations, or the initial state applies")]
    internal static partial void SeedKeyVersionSkewed(SafeLogger logger, string key);

    [LoggerMessage(EventId = 2016, Level = LogLevel.Debug, Message = "Slice '{Key}' was left out of the pause seed: its hydration attempt is still running, or its scope is not known or is null")]
    internal static partial void SeedKeyLeftOut(SafeLogger logger, string key);

    [LoggerMessage(EventId = 2017, Level = LogLevel.Debug, Message = "The pause seed's scoped slices {Keys} were dropped: the store's first hydration attempt was superseded, or its scope does not hash to the one they were captured under; storage or the initial state applies")]
    internal static partial void ScopedSeedDropped(SafeLogger logger, string[] keys);

    [LoggerMessage(EventId = 2020, Level = LogLevel.Information, Message = "PersistStorage.Server is inert in the browser: slices {Keys} are not persisted here, and restore only from the prerender seed when they are also Prerender<T>")]
    internal static partial void ServerStorageInert(SafeLogger logger, string[] keys);

    [LoggerMessage(EventId = 2021, Level = LogLevel.Warning, Message = "Slice '{Key}' was left out of the prerender seed: its include predicate threw, its state can't be serialized, or it would push the seed's estimated wire size past PrerenderSeedMaxWireBytes; the interactive side loads it again")]
    internal static partial void SeedSliceOmitted(SafeLogger logger, string key, Exception? exception);

    [LoggerMessage(EventId = 2022, Level = LogLevel.Warning, Message = "No prerender seed arrived within PrerenderSeedWaitTimeout ({Timeout}): don't await a preload before RunAsync, or render <DuckyInitializer> (or a Ducky component) first")]
    internal static partial void SeedWaitTimedOut(SafeLogger logger, TimeSpan timeout);

    [LoggerMessage(EventId = 2023, Level = LogLevel.Warning, Message = "The value of '{Key}' is {Length} bytes, above MaxPayloadBytes ({MaxPayloadBytes}); read as not found until the next write replaces it")]
    internal static partial void PayloadTooLarge(SafeLogger logger, string key, long length, int maxPayloadBytes);

    [LoggerMessage(EventId = 2024, Level = LogLevel.Warning, Message = "A telemetry listener threw in {Call}; the step goes on")]
    internal static partial void TelemetryFailed(SafeLogger logger, Exception exception, string call);

    [LoggerMessage(EventId = 2025, Level = LogLevel.Debug, Message = "Init ended (overflow abort or store disposed) before the browser's prerender seed settled; the seed is not restored, the live store is authoritative")]
    internal static partial void SeedSkippedAfterAbort(SafeLogger logger);

    [LoggerMessage(EventId = 2026, Level = LogLevel.Warning, Message = "Pulling the value of '{Key}' through storageGetStream failed; read as not found")]
    internal static partial void PullFailed(SafeLogger logger, Exception exception, string key);

    [LoggerMessage(EventId = 2027, Level = LogLevel.Information, Message = "The storage scope resolved to null (an anonymous user): scoped slices are neither read nor written in this store, never under a shared key")]
    internal static partial void NullScope(SafeLogger logger);

    [LoggerMessage(EventId = 2030, Level = LogLevel.Debug, Message = "The value of '{Key}' is not a 2.x envelope (1.x or foreign data); discarded")]
    internal static partial void NotAnEnvelope(SafeLogger logger, string key);

    [LoggerMessage(EventId = 2031, Level = LogLevel.Warning, Message = "The envelope of '{Key}' has version {Found}, newer than version {Version}; read as not found")]
    internal static partial void NewerEnvelope(SafeLogger logger, string key, int found, int version);

    [LoggerMessage(EventId = 2032, Level = LogLevel.Debug, Message = "The envelope of '{Key}' is older than its MaxAge; discarded")]
    internal static partial void ExpiredEnvelope(SafeLogger logger, string key);

    [LoggerMessage(EventId = 2033, Level = LogLevel.Warning, Message = "The envelope of '{Key}' could not be read as {Type} (malformed, a migration failed or the state is null); the state is kept")]
    internal static partial void UnreadableEnvelope(SafeLogger logger, Exception? exception, string key, Type type);

    [LoggerMessage(EventId = 2040, Level = LogLevel.Debug, Message = "ClearPersistedState skipped slice '{Key}': the scope of the clear's epoch is null or not resolved yet, so no key names it")]
    internal static partial void ClearSkipped(SafeLogger logger, string key);

    [LoggerMessage(EventId = 2041, Level = LogLevel.Debug, Message = "The read result of hydration attempt {Epoch} was discarded: the HydrationTimeout deadline, an init abort or a newer scope switch already ended the attempt")]
    internal static partial void HydrationResultDiscarded(SafeLogger logger, int epoch);

    [LoggerMessage(EventId = 2042, Level = LogLevel.Error, Message = "The scope switch of epoch {Epoch} failed; its attempt ends in HydrationFailed")]
    internal static partial void ScopeSwitchFailed(SafeLogger logger, Exception exception, int epoch);

    [LoggerMessage(EventId = 2043, Level = LogLevel.Error, Message = "Resolving the AuthenticationStateProvider failed: this store does not follow user changes")]
    internal static partial void AuthSubscribeFailed(SafeLogger logger, Exception exception);

    [LoggerMessage(EventId = 2045, Level = LogLevel.Debug, Message = "The user change re-asserted the scope of epoch {Epoch} (a circuit reconnect): absorbed, with no reset and no read")]
    internal static partial void ScopeReasserted(SafeLogger logger, int epoch);

    [LoggerMessage(EventId = 2050, Level = LogLevel.Debug, Message = "Storage notification for '{Key}' ignored: not the current key of a slice this store syncs from that source")]
    internal static partial void CrossTabKeyIgnored(SafeLogger logger, string key);

    [LoggerMessage(EventId = 2051, Level = LogLevel.Warning, Message = "Storage notification for '{Key}' could not be read (a disconnect, an interop timeout or a failed pull); ignored")]
    internal static partial void CrossTabNotificationFailed(SafeLogger logger, Exception exception, string key);

    [LoggerMessage(EventId = 2052, Level = LogLevel.Warning, Message = "The storage registration (watchStorage) of store '{Id}' failed (rejected by ducky.js, or the module was gone); this store receives no cross-tab or same-document storage notifications")]
    internal static partial void CrossTabWatchFailed(SafeLogger logger, Exception exception, string id);

    [LoggerMessage(EventId = 2053, Level = LogLevel.Warning, Message = "Removing the storage registration (unwatchStorage) of store '{Id}' failed; ducky.js drops the id once its deliveries keep failing")]
    internal static partial void CrossTabUnwatchFailed(SafeLogger logger, Exception exception, string id);

    [LoggerMessage(EventId = 2054, Level = LogLevel.Debug, Message = "Storage removal of '{Key}' restores nothing: its baseline already reads as absent, so a local change may still be waiting for its first write")]
    internal static partial void CrossTabRemovalKept(SafeLogger logger, string key);

    [LoggerMessage(EventId = 2055, Level = LogLevel.Debug, Message = "ducky.js no longer knows store '{Id}' (its registration was pruned): watchStorage is issued again and every registered area is re-read")]
    internal static partial void CrossTabReRegistered(SafeLogger logger, string id);

    [LoggerMessage(EventId = 2056, Level = LogLevel.Debug, Message = "Storage notification for '{Key}' read what this store's own write or removal in flight may still change; read again once that call resolved")]
    internal static partial void CrossTabReceiptWaits(SafeLogger logger, string key);

    [LoggerMessage(EventId = 2060, Level = LogLevel.Warning, Message = "Redux DevTools did not connect within HydrationTimeout ({Timeout}), or the connect was interrupted or rejected; DevTools is inert for this store")]
    internal static partial void DevToolsConnectFailed(SafeLogger logger, Exception? exception, TimeSpan timeout);

    [LoggerMessage(EventId = 2061, Level = LogLevel.Warning, Message = "The Redux DevTools extension is not installed in this browser; DevTools is inert for this store")]
    internal static partial void DevToolsExtensionAbsent(SafeLogger logger);

    [LoggerMessage(EventId = 2062, Level = LogLevel.Debug, Message = "ducky.js no longer knows the DevTools connection of store '{Id}' (pruned); DevTools is inert for this store")]
    internal static partial void DevToolsUnknownId(SafeLogger logger, string id);

    [LoggerMessage(EventId = 2063, Level = LogLevel.Warning, Message = "Sending @@INIT or an action to Redux DevTools failed or was interrupted; DevTools is inert for this store, since its history could no longer match the extension's")]
    internal static partial void DevToolsSendFailed(SafeLogger logger, Exception? exception);

    [LoggerMessage(EventId = 2064, Level = LogLevel.Warning, Message = "Disconnecting store '{Id}' from Redux DevTools (devtoolsDisconnect) failed; ducky.js drops the id once its deliveries keep failing")]
    internal static partial void DevToolsDisconnectFailed(SafeLogger logger, Exception exception, string id);

    [LoggerMessage(EventId = 2065, Level = LogLevel.Debug, Message = "Redux DevTools message {Seq} ignored (type '{Type}', too large: {TooLarge})")]
    internal static partial void DevToolsMessageIgnored(SafeLogger logger, long seq, string? type, bool tooLarge);

    [LoggerMessage(EventId = 2066, Level = LogLevel.Debug, Message = "Redux DevTools jump to index {Index} ignored: the history no longer holds it (MaxAge)")]
    internal static partial void DevToolsIndexEvicted(SafeLogger logger, long index);
}
