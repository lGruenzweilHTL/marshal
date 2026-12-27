namespace Marshal.Abstractions.Tasks;

/// <summary>
/// The current owner's kill switch for background work. Activating it stops every running agent task, cancels running
/// and due one-time tasks and pauses new agent task starts until it is released. Recurring tasks, tasks with a future
/// start and tasks waiting for an approval or input are kept. System tasks are not affected. Every use is audited.
/// </summary>
public interface IKillSwitch
{
    Task<bool> IsActiveAsync(CancellationToken cancellationToken);

    /// <summary>Activates the switch; returns how many tasks were cancelled or had a run stopped.</summary>
    Task<int> ActivateAsync(CancellationToken cancellationToken);

    Task ReleaseAsync(CancellationToken cancellationToken);
}
