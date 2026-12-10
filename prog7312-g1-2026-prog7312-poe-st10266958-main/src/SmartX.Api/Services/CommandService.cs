using SmartX.Shared.Models;

namespace SmartX.Api.Services;

// Handles manual commands like turning the pump on, toggling relays,
// or closing all the valves.
// Each command that makes a change is saved on a stack so it can be undone.
// When Undo is called, the last command is reversed first (LIFO).
// For example, if all the valves are closed, Undo restores them to how
// they were before, including any valves that were already open.
public class CommandService
{
    private const int MaxLogEntries = 100;

    private readonly Stack<DeviceCommand> _undoStack = new();
    private readonly List<DeviceCommand> _log = new();
    private readonly DeviceRegistry _devices;
    private readonly PatternEngine _patterns;
    private readonly object _gate = new();

    public CommandService(DeviceRegistry devices, PatternEngine patterns)
    {
        _devices = devices;
        _patterns = patterns;
    }

    public static string Label(CommandType type) => type switch
    {
        CommandType.PumpOn => "Pump ON",
        CommandType.PumpOff => "Pump OFF",
        CommandType.RelayOn => "Relay ON",
        CommandType.RelayOff => "Relay OFF",
        CommandType.RelayToggle => "Relay TOGGLE",
        CommandType.ValveOpen => "Valve OPEN",
        CommandType.ValveClose => "Valve CLOSE",
        CommandType.ShutdownAllValves => "Shut down ALL valves",
        _ => type.ToString()
    };

    private static bool? DesiredState(CommandType type) => type switch
    {
        CommandType.PumpOn or CommandType.RelayOn or CommandType.ValveOpen => true,
        CommandType.PumpOff or CommandType.RelayOff or CommandType.ValveClose or CommandType.ShutdownAllValves => false,
        _ => null // toggle depends on the current state
    };

    // would running this actually change anything? used so we never
    // suggest "Pump ON" when the pump is already on
    public bool WouldChange(CommandType type, string? mac)
    {
        if (type == CommandType.ShutdownAllValves)
        {
            return _devices.GetAll().Any(d => d.Category == SensorCategory.Actuator && d.ActuatorOn);
        }

        if (string.IsNullOrWhiteSpace(mac)) return false;
        var device = _devices.Get(mac);
        if (device is null || device.Category != SensorCategory.Actuator) return false;

        var desired = DesiredState(type);
        return desired is null || desired.Value != device.ActuatorOn;
    }

    public CommandResult Issue(CommandType type, string? mac, bool fromSuggestion = false)
    {
        lock (_gate)
        {
            var changes = new List<ActuatorChange>();
            string description;
            string? targetMac = null;

            if (type == CommandType.ShutdownAllValves)
            {
                var open = _devices.GetAll().Where(d => d.Category == SensorCategory.Actuator && d.ActuatorOn).ToList();
                if (open.Count == 0)
                {
                    return new CommandResult(false, "Nothing to do - every valve is already closed.", null);
                }

                foreach (var device in open)
                {
                    _devices.TrySetActuator(device.MacAddress, false, out var previous);
                    changes.Add(new ActuatorChange(device.MacAddress, device.SensorId, previous, false));
                }
                description = $"{Label(type)} ({changes.Count} device(s))";
            }
            else
            {
                if (string.IsNullOrWhiteSpace(mac))
                {
                    return new CommandResult(false, "A target device MAC address is required.", null);
                }

                var device = _devices.Get(mac);
                if (device is null)
                {
                    return new CommandResult(false, $"Unknown device {mac}.", null);
                }

                if (device.Category != SensorCategory.Actuator)
                {
                    return new CommandResult(false, $"{device.Location} is a sensor, commands only work on actuators.", null);
                }

                var desired = DesiredState(type) ?? !device.ActuatorOn;
                if (desired == device.ActuatorOn)
                {
                    return new CommandResult(false, $"{device.Location} is already {(desired ? "ON" : "OFF")}.", null);
                }

                _devices.TrySetActuator(device.MacAddress, desired, out var previous);
                changes.Add(new ActuatorChange(device.MacAddress, device.SensorId, previous, desired));
                description = $"{Label(type)} - {device.Location}";
                targetMac = device.MacAddress;
            }

            var command = new DeviceCommand
            {
                Type = type,
                TargetMac = targetMac,
                Description = description,
                Source = fromSuggestion ? "Suggestion" : "Manual",
                Changes = changes
            };

            _undoStack.Push(command);
            AddToLog(command);

            // the suggestion engine learns from what the operator does
            _patterns.RecordCommand(type, targetMac, command.IssuedAt);

            return new CommandResult(true, $"Done: {description}", command);
        }
    }

    public CommandResult Undo()
    {
        lock (_gate)
        {
            if (!_undoStack.TryPop(out var last))
            {
                return new CommandResult(false, "Nothing to undo.", null);
            }

            // put every device back exactly how it was before that command
            foreach (var change in last.Changes)
            {
                _devices.TrySetActuator(change.MacAddress, change.Previous, out _);
            }

            last.Undone = true;

            var undoEntry = new DeviceCommand
            {
                Type = last.Type,
                TargetMac = last.TargetMac,
                Description = $"UNDO: {last.Description}",
                Source = "Undo",
                Changes = last.Changes.Select(c => new ActuatorChange(c.MacAddress, c.SensorId, c.Current, c.Previous)).ToList()
            };
            AddToLog(undoEntry);

            return new CommandResult(true, $"Reverted: {last.Description}", undoEntry);
        }
    }

    public CommandHistoryResponse GetHistory()
    {
        lock (_gate)
        {
            return new CommandHistoryResponse(
                UndoStack: _undoStack.ToList(), // Stack enumerates top first
                Log: _log.AsEnumerable().Reverse().Take(30).ToList());
        }
    }

    private void AddToLog(DeviceCommand command)
    {
        _log.Add(command);
        if (_log.Count > MaxLogEntries) _log.RemoveAt(0);
    }
}
