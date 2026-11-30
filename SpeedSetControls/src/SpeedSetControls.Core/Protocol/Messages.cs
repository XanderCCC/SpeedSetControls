namespace SpeedSetControls.Core.Protocol;

/// <summary>Any parsed protocol line. See docs/PROTOCOL.md for the wire format.</summary>
public abstract record Message;

// ───────────── Module → PC ─────────────

public abstract record ModuleMessage : Message;

/// <summary>Reply to WHO: <c>ID &lt;module&gt; &lt;firmware&gt; &lt;protocol&gt;</c>.</summary>
public sealed record IdentityMessage(ModuleId Module, string Firmware, int ProtocolVersion) : ModuleMessage;

/// <summary>An input changed (or was reported by SYNC): <c>I &lt;control&gt; &lt;value&gt;</c>.</summary>
public sealed record InputMessage(string Control, int Value) : ModuleMessage;

public sealed record PongMessage : ModuleMessage;

/// <summary><c>ERR &lt;code&gt; [detail]</c></summary>
public sealed record ErrorMessage(string Code, string Detail) : ModuleMessage;

/// <summary>Free-text diagnostic from the firmware: <c>LOG &lt;text&gt;</c>.</summary>
public sealed record LogMessage(string Text) : ModuleMessage;

// ───────────── PC → Module ─────────────

public abstract record HostCommand : Message;

public sealed record WhoCommand : HostCommand;

/// <summary>Ask the module to report every input once.</summary>
public sealed record SyncCommand : HostCommand;

/// <summary>Set an LED/lamp: <c>L &lt;control&gt; &lt;0..255&gt;</c>.</summary>
public sealed record LedCommand(string Control, int Level) : HostCommand;

/// <summary>Move a gauge: <c>G &lt;control&gt; &lt;0..1000&gt;</c> (per-mille of full scale).</summary>
public sealed record GaugeCommand(string Control, int Position) : HostCommand;

public sealed record AllOffCommand : HostCommand;

/// <summary>Re-home all gauges.</summary>
public sealed record HomeCommand : HostCommand;

public sealed record PingCommand : HostCommand;
