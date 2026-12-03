using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Jint;
using Jint.Native;
using Jint.Native.Function;
using Jint.Native.Json;
using Jint.Native.Object;
using Jint.Native.Promise;
using Jint.Runtime;
using Jint.Runtime.Interop;

namespace TerminusScript;

public sealed record ScriptLimits
{
    public int StatementsPerTurn { get; init; } = 100_000;
    public long MemoryPerTurn { get; init; } = 16_000_000;
    public TimeSpan TurnTimeout { get; init; } = TimeSpan.FromSeconds(1);
    public int RecursionDepth { get; init; } = 256;
    public TimeSpan HandlerDeadline { get; init; } = TimeSpan.FromSeconds(60);
    public int MaxPending { get; init; } = 16;
    public int MaxTimers { get; init; } = 8;
    public int MaxQueuedEvents { get; init; } = 64;
    public TimeSpan MinEvery { get; init; } = TimeSpan.FromSeconds(5);
    public int MaxLogLine { get; init; } = 4096;
    public TimeSpan RestartDelay { get; init; } = TimeSpan.FromSeconds(5);
}

/// <summary>Why a script stopped doing something. <see cref="Counts"/> failures count toward disabling the script;
/// <see cref="Restarts"/> ones discarded its engine, which is rebuilt from the source after a delay.</summary>
public sealed record ScriptFailure(string Reason, bool Counts, bool Restarts);

/// <summary>One script: its own thread owning one Jint engine, running events, timers and host results one at a time,
/// with any number of async tasks interleaving at their awaits.</summary>
public sealed class ScriptRuntime : IDisposable
{
    private readonly string source;
    private readonly Caller caller;
    private readonly IReadOnlyList<GameFunction> functions;
    private readonly IReadOnlyList<GameRead> reads;
    private readonly Func<string> state;
    private readonly ScriptStore store;
    private readonly ScriptLimits limits;
    private readonly ActionBudget budget;
    private readonly ActionBudget globalBudget;
    private readonly Action<string> log;
    private readonly Action<ScriptFailure> failed;

    private readonly BlockingCollection<Action> work = new();
    private readonly CancellationTokenSource stopping = new();
    private readonly Thread thread;
    private readonly Timer watchdog;

    private readonly Dictionary<string, List<JsValue>> handlers = [];
    private readonly List<Expectation> expectations = [];
    private readonly List<Timer> timers = [];
    private readonly Dictionary<int, Run> runs = [];
    private readonly Dictionary<string, long> cooldowns = [];

    private readonly string settings;
    private Engine? engine;
    private int generation;
    private int nextRun;
    private int queuedEvents;
    private int droppedEvents;

    public ScriptRuntime(
        string source,
        Meta meta,
        Caller caller,
        IEnumerable<GameFunction> functions,
        IEnumerable<GameRead> reads,
        Func<string> state,
        ScriptStore store,
        ScriptLimits limits,
        ActionBudget globalBudget,
        Action<string> log,
        Action<ScriptFailure> failed,
        string settings = "{}")
    {
        this.source = source;
        this.settings = settings;
        this.caller = caller;
        this.functions = functions.ToList();
        this.reads = reads.ToList();
        this.state = state;
        this.store = store;
        this.limits = limits;
        this.globalBudget = globalBudget;
        this.log = log;
        this.failed = failed;
        budget = new ActionBudget(meta.ActsPerMinute);
        thread = new Thread(Loop) { IsBackground = true, Name = $"TerminusScript {meta.Name}" };
        watchdog = new Timer(_ => Post(CheckDeadlines), null, Timeout.Infinite, Timeout.Infinite);
    }

    public int DroppedEvents => Volatile.Read(ref droppedEvents);

    public bool Running => Volatile.Read(ref engine) is not null;

    public void Start()
    {
        thread.Start();
        Post(Build);
        watchdog.Change(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    /// <summary>Raises an event in this script. Safe from any thread; beyond the queue bound the event is dropped and
    /// counted.</summary>
    public void Raise(string kind, JsonObject payload)
    {
        if (Interlocked.Increment(ref queuedEvents) > limits.MaxQueuedEvents)
        {
            Interlocked.Decrement(ref queuedEvents);
            Interlocked.Increment(ref droppedEvents);
            return;
        }

        var json = payload.ToJsonString();
        if (!Post(() =>
            {
                Interlocked.Decrement(ref queuedEvents);
                Dispatch(kind, json);
            }))
            Interlocked.Decrement(ref queuedEvents);
    }

    public void Dispose()
    {
        if (stopping.IsCancellationRequested) return;
        stopping.Cancel();
        watchdog.Dispose();
        work.CompleteAdding();
        if (thread.IsAlive && Thread.CurrentThread != thread) thread.Join(TimeSpan.FromSeconds(5));
        foreach (var timer in timers) timer.Dispose();
        foreach (var expectation in expectations) expectation.Timer.Dispose();
        store.Flush();
    }

    private bool Post(Action item)
    {
        try
        {
            work.Add(item);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private void PostFor(int forGeneration, Action item) => Post(() =>
    {
        if (forGeneration == generation && engine is not null) Turn(item);
    });

    private void Loop()
    {
        foreach (var item in work.GetConsumingEnumerable())
        {
            if (stopping.IsCancellationRequested) break;
            try
            {
                item();
            }
            catch (Exception e)
            {
                Fail(new ScriptFailure($"host error: {e.Message}", Counts: true, Restarts: true));
            }
        }
    }

    private void Build()
    {
        engine = new Engine(options => options
            .Strict()
            .LimitRecursion(limits.RecursionDepth)
            .MaxStatements(limits.StatementsPerTurn)
            .LimitMemory(limits.MemoryPerTurn)
            .TimeoutInterval(limits.TurnTimeout)
            .CancellationToken(stopping.Token)
            .DisableStringCompilation());
        Bind(engine);
        engine.SetValue("settings", new JsonParser(engine).Parse(settings));
        engine.Execute("Object.freeze(settings)");
        Turn(() => engine.Execute(source));
    }

    /// <summary>Runs one piece of script work and the promise jobs it queues, inside fresh per-turn limits.</summary>
    private void Turn(Action body)
    {
        var current = engine!;
        try
        {
            current.Constraints.Reset();
            current.SetValue("state", new JsonParser(current).Parse(state()));
            body();
            current.Advanced.ProcessTasks();
        }
        catch (JavaScriptException e)
        {
            Fail(new ScriptFailure(e.Message, Counts: true, Restarts: false));
        }
        catch (Exception e) when (!stopping.IsCancellationRequested && IsLimit(e))
        {
            Fail(new ScriptFailure($"{LimitName(e)}: {e.Message}", Counts: true, Restarts: true));
        }
    }

    private static bool IsLimit(Exception e) => e is StatementsCountOverflowException or MemoryLimitExceededException
        or TimeoutException or ExecutionCanceledException or RecursionDepthOverflowException;

    private static string LimitName(Exception e) => e switch
    {
        StatementsCountOverflowException => "statement limit",
        MemoryLimitExceededException => "memory limit",
        TimeoutException => "time limit",
        RecursionDepthOverflowException => "recursion limit",
        _ => "stopped",
    };

    private void Fail(ScriptFailure failure)
    {
        if (stopping.IsCancellationRequested) return;
        if (failure.Restarts) Discard();
        failed(failure);
        if (!failure.Restarts) return;
        var restart = generation;
        var timer = new Timer(_ => Post(() =>
        {
            if (generation == restart && engine is null) Build();
        }));
        timer.Change(limits.RestartDelay, Timeout.InfiniteTimeSpan);
    }

    private void Discard()
    {
        generation++;
        engine = null;
        handlers.Clear();
        foreach (var timer in timers) timer.Dispose();
        timers.Clear();
        foreach (var expectation in expectations) expectation.Timer.Dispose();
        expectations.Clear();
        runs.Clear();
    }

    private void CheckDeadlines()
    {
        store.Flush();
        if (engine is null) return;
        var now = Environment.TickCount64;
        var late = runs.Values.FirstOrDefault(run => run.Deadline && now - run.Started > limits.HandlerDeadline.TotalMilliseconds);
        if (late is not null)
            Fail(new ScriptFailure($"{late.What} ran longer than {limits.HandlerDeadline.TotalSeconds:0} s", Counts: true, Restarts: true));
    }

    private void Dispatch(string kind, string json)
    {
        if (engine is null)
        {
            Interlocked.Increment(ref droppedEvents);
            return;
        }

        Turn(() =>
        {
            var current = engine!;
            var payload = new JsonParser(current).Parse(json);
            foreach (var expectation in expectations.Where(e => e.Kind == kind).ToList())
            {
                if (!Matches(current, expectation.Match, payload)) continue;
                expectations.Remove(expectation);
                expectation.Timer.Dispose();
                runs.Remove(expectation.Run);
                expectation.Promise.Resolve(payload);
            }

            foreach (var handler in handlers.GetValueOrDefault(kind) ?? [])
            {
                if (runs.Count >= limits.MaxPending)
                {
                    Interlocked.Increment(ref droppedEvents);
                    continue;
                }

                Start(handler, [payload], deadline: true, $"handler for {kind}");
            }
        });
    }

    private bool Matches(Engine current, JsValue match, JsValue payload)
    {
        try
        {
            return match switch
            {
                Jint.Native.JsRegExp regExp => TypeConverter.ToBoolean(current.Invoke(regExp.Get("test"), regExp, [payload.AsObject().Get("text")])),
                Function function => TypeConverter.ToBoolean(current.Invoke(function, JsValue.Undefined, [payload])),
                ObjectInstance fields => fields.GetOwnPropertyKeys(Jint.Runtime.Types.String)
                    .All(key => payload.AsObject().Get(key).Equals(fields.Get(key))),
                _ => true,
            };
        }
        catch (JavaScriptException e)
        {
            Log($"expect match failed: {e.Message}");
            return false;
        }
    }

    private void Start(JsValue function, JsValue[] arguments, bool deadline, string what)
    {
        var current = engine!;
        var id = ++nextRun;
        runs[id] = new Run(Environment.TickCount64, deadline, what);
        JsValue result;
        try
        {
            result = current.Invoke(function, arguments);
        }
        catch (JavaScriptException e)
        {
            runs.Remove(id);
            Fail(new ScriptFailure($"{what}: {e.Message}", Counts: true, Restarts: false));
            return;
        }

        if (!IsThenable(result))
        {
            runs.Remove(id);
            return;
        }

        var fulfilled = new ClrFunction(current, "", (_, _) =>
        {
            runs.Remove(id);
            return JsValue.Undefined;
        });
        var rejected = new ClrFunction(current, "", (_, reason) =>
        {
            runs.Remove(id);
            Rejected(what, reason.Length > 0 ? reason[0] : JsValue.Undefined);
            return JsValue.Undefined;
        });
        current.Invoke(result.AsObject().Get("then"), result, [fulfilled, rejected]);
    }

    private static bool IsThenable(JsValue value) => value.IsObject() && value.AsObject().Get("then") is Function;

    private void Rejected(string what, JsValue reason)
    {
        var name = reason is ObjectInstance error ? error.Get("name").ToString() : "";
        var message = reason is ObjectInstance withMessage ? withMessage.Get("message").ToString() : reason.ToString();
        if (name == "PermissionError")
        {
            Log($"{what}: {message}");
            return;
        }

        Fail(new ScriptFailure($"{what}: {message}", Counts: true, Restarts: false));
    }

    private void Log(string text) =>
        log(text.Length <= limits.MaxLogLine ? text : text[..limits.MaxLogLine] + "…");

    private JsValue Error(Engine current, string name, string message)
    {
        var error = current.Intrinsics.Error.Construct([message], current.Intrinsics.Error);
        error.Set("name", name);
        return error;
    }

    private static JavaScriptException Thrown(Engine current, string message) => new(current.Intrinsics.Error, message);

    private void Bind(Engine current)
    {
        void Set(string name, Func<JsValue[], JsValue> body) =>
            current.SetValue(name, new ClrFunction(current, name, (_, arguments) => body(arguments)));

        JsValue Argument(JsValue[] arguments, int index) => index < arguments.Length ? arguments[index] : JsValue.Undefined;

        Function Callable(JsValue value, string what) =>
            value as Function ?? throw Thrown(current, $"{what} must be a function");

        double Number(JsValue value, string what) =>
            value.IsNumber() ? value.AsNumber() : throw Thrown(current, $"{what} must be a number");

        Set("meta", _ => JsValue.Undefined);

        Set("on", arguments =>
        {
            var kind = Argument(arguments, 0).ToString();
            var function = Callable(Argument(arguments, 1), "on's handler");
            if (!handlers.TryGetValue(kind, out var list)) handlers[kind] = list = [];
            list.Add(function);
            return JsValue.Undefined;
        });

        Set("every", arguments => Schedule(current, Number(Argument(arguments, 0), "every's seconds") * 1000,
            Callable(Argument(arguments, 1), "every's callback"), repeat: true));

        Set("after", arguments => Schedule(current, Number(Argument(arguments, 0), "after's delay"),
            Callable(Argument(arguments, 1), "after's callback"), repeat: false));

        Set("task", arguments =>
        {
            var function = Callable(Argument(arguments, 0), "task's body");
            if (runs.Count >= limits.MaxPending) throw Thrown(current, $"at most {limits.MaxPending} tasks may be pending");
            Start(function, [], deadline: false, "task");
            return JsValue.Undefined;
        });

        Set("sleep", arguments =>
        {
            var milliseconds = Math.Max(0, Number(Argument(arguments, 0), "sleep's delay"));
            var promise = current.Advanced.RegisterPromise();
            var forGeneration = generation;
            Timer? timer = null;
            timer = new Timer(_ =>
            {
                timer!.Dispose();
                PostFor(forGeneration, () => promise.Resolve(JsValue.Undefined));
            });
            timer.Change(TimeSpan.FromMilliseconds(milliseconds), Timeout.InfiniteTimeSpan);
            return promise.Promise;
        });

        Set("expect", arguments =>
        {
            var kind = Argument(arguments, 0).ToString();
            var match = Argument(arguments, 1);
            var milliseconds = Math.Max(0, Number(Argument(arguments, 2), "expect's timeout"));
            if (runs.Count >= limits.MaxPending) throw Thrown(current, $"at most {limits.MaxPending} tasks may be pending");
            var promise = current.Advanced.RegisterPromise();
            var id = ++nextRun;
            runs[id] = new Run(Environment.TickCount64, Deadline: false, $"expect {kind}");
            var forGeneration = generation;
            Expectation? expectation = null;
            var timer = new Timer(_ => PostFor(forGeneration, () =>
            {
                if (!expectations.Remove(expectation!)) return;
                runs.Remove(id);
                promise.Resolve(JsValue.Null);
            }));
            expectation = new Expectation(kind, match, promise, timer, id);
            expectations.Add(expectation);
            timer.Change(TimeSpan.FromMilliseconds(milliseconds), Timeout.InfiniteTimeSpan);
            return promise.Promise;
        });

        Set("random", arguments =>
        {
            var low = (int)Number(Argument(arguments, 0), "random's low");
            var high = (int)Number(Argument(arguments, 1), "random's high");
            return high < low ? throw Thrown(current, "random's high is below its low") : Random.Shared.Next(low, high + 1);
        });

        Set("cooldown", arguments =>
        {
            var key = Argument(arguments, 0).ToString();
            var milliseconds = Number(Argument(arguments, 1), "cooldown's seconds") * 1000;
            var now = Environment.TickCount64;
            if (cooldowns.TryGetValue(key, out var until) && now < until) return false;
            cooldowns[key] = now + (long)milliseconds;
            return true;
        });

        Set("today", _ => DateTime.Now.ToString("yyyy-MM-dd"));

        Set("log", arguments =>
        {
            Log(string.Join(" ", arguments.Select(argument => argument.ToString())));
            return JsValue.Undefined;
        });

        Set("granted", arguments =>
            Enum.TryParse<Permission>(Argument(arguments, 0).ToString(), out var permission) && caller.Has(permission));

        var storeObject = new JsObject(current);
        void StoreFunction(string name, Func<JsValue[], JsValue> body) =>
            storeObject.Set(name, new ClrFunction(current, name, (_, arguments) => body(arguments)));
        StoreFunction("get", arguments => store.Get(Argument(arguments, 0).ToString()) is { } json
            ? new JsonParser(current).Parse(json)
            : JsValue.Undefined);
        StoreFunction("set", arguments =>
        {
            var serialized = new JsonSerializer(current).Serialize(Argument(arguments, 1));
            if (!serialized.IsString()) throw Thrown(current, "store.set needs a JSON value");
            try
            {
                store.Set(Argument(arguments, 0).ToString(), serialized.AsString());
            }
            catch (InvalidOperationException e)
            {
                throw Thrown(current, e.Message);
            }

            return JsValue.Undefined;
        });
        StoreFunction("delete", arguments =>
        {
            store.Delete(Argument(arguments, 0).ToString());
            return JsValue.Undefined;
        });
        StoreFunction("keys", arguments => JsValue.FromObject(current,
            store.Keys(arguments.Length > 0 ? arguments[0].ToString() : "").ToArray()));
        current.SetValue("store", storeObject);

        foreach (var function in functions) Set(function.Name, arguments => Call(current, function, arguments));
        foreach (var read in reads)
            Set(read.Name, arguments => read.Read(Json(current, arguments)) is { } result
                ? new JsonParser(current).Parse(result.ToJsonString())
                : JsValue.Null);
    }

    private JsValue Schedule(Engine current, double milliseconds, Function callback, bool repeat)
    {
        if (repeat && milliseconds < limits.MinEvery.TotalMilliseconds)
            throw Thrown(current, $"every runs at most once per {limits.MinEvery.TotalSeconds:0} s");
        if (timers.Count >= limits.MaxTimers) throw Thrown(current, $"at most {limits.MaxTimers} timers");

        var forGeneration = generation;
        var delay = TimeSpan.FromMilliseconds(Math.Max(0, milliseconds));
        Timer? timer = null;
        var busy = false;
        timer = new Timer(_ => PostFor(forGeneration, () =>
        {
            if (!repeat)
            {
                timers.Remove(timer!);
                timer!.Dispose();
            }

            if (busy || runs.Count >= limits.MaxPending) return;
            busy = true;
            Start(new ClrFunction(current, "", (_, _) =>
            {
                var result = current.Invoke(callback, []);
                return IsThenable(result)
                    ? current.Invoke(result.AsObject().Get("finally"), result, [new ClrFunction(current, "", (_, _) => { busy = false; return JsValue.Undefined; })])
                    : Done();
            }), [], deadline: true, repeat ? "every callback" : "after callback");
            return;

            JsValue Done()
            {
                busy = false;
                return JsValue.Undefined;
            }
        }));
        timers.Add(timer);
        timer.Change(delay, repeat ? delay : Timeout.InfiniteTimeSpan);

        var handle = new JsObject(current);
        handle.Set("cancel", new ClrFunction(current, "cancel", (_, _) =>
        {
            if (timers.Remove(timer)) timer.Dispose();
            return JsValue.Undefined;
        }));
        return handle;
    }

    private JsValue Call(Engine current, GameFunction function, JsValue[] arguments)
    {
        var json = Json(current, arguments);
        var promise = current.Advanced.RegisterPromise();
        if (function.Acts && !(budget.TryTake() && globalBudget.TryTake()))
        {
            promise.Reject(Error(current, "BudgetError", $"{caller.Name} is over its action budget"));
            return promise.Promise;
        }

        var forGeneration = generation;
        Task.Run(() => function.Call(caller, json, stopping.Token), stopping.Token).ContinueWith(task => PostFor(forGeneration, () =>
        {
            if (task.IsCompletedSuccessfully)
            {
                promise.Resolve(task.Result is { } result ? new JsonParser(current).Parse(result.ToJsonString()) : JsValue.Undefined);
                return;
            }

            var cause = task.Exception?.InnerException;
            promise.Reject(Error(current, cause is PermissionException ? "PermissionError" : "Error",
                cause?.Message ?? $"{function.Name} was cancelled"));
        }), TaskScheduler.Default);
        return promise.Promise;
    }

    private static JsonArray Json(Engine current, JsValue[] arguments)
    {
        var serializer = new JsonSerializer(current);
        return new JsonArray(arguments
            .Select(argument => serializer.Serialize(argument) is var text && text.IsString() ? JsonNode.Parse(text.AsString()) : null)
            .ToArray());
    }

    private sealed record Run(long Started, bool Deadline, string What);

    private sealed record Expectation(string Kind, JsValue Match, ManualPromise Promise, Timer Timer, int Run);
}
