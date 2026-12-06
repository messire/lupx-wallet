namespace LupexWallet.IntegrationTests.Infrastructure;

/// <summary>
/// Подменяемые часы приложения для интеграционных тестов (ADR-0017 §2): пока время не
/// зафиксировано, ведут себя как <see cref="TimeProvider.System"/>; после <see cref="SetUtcNow"/>
/// возвращают зафиксированный момент. Один экземпляр на <see cref="LupexWalletApiFactory"/>;
/// <see cref="ApiTestFixture.ResetAsync"/> сбрасывает фиксацию перед каждым тестом.
/// </summary>
public sealed class TestTimeProvider : TimeProvider
{
    private readonly object _gate = new();
    private DateTimeOffset? _fixedUtcNow;

    /// <summary>Фиксирует «сейчас» (UTC) для всех чтений часов приложения.</summary>
    public void SetUtcNow(DateTimeOffset utcNow)
    {
        lock (_gate)
        {
            _fixedUtcNow = utcNow.ToUniversalTime();
        }
    }

    /// <summary>Возвращает часы к системному времени.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _fixedUtcNow = null;
        }
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return _fixedUtcNow ?? System.GetUtcNow();
        }
    }
}
