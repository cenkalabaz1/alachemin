namespace Alachemin.Core.Reading;

/// <summary>
/// Okuma hattında aynı anda tek kare (Analiz §5.1). Meşgulken gelen kareler atlanır ama SONUNCUSU hatırlanır;
/// okuma bitince o kare hemen okunur. Okuma <see cref="StuckAfter"/>'dan uzun sürerse takıldı sayılıp bırakılır
/// (geç biten eski okumanın sonucu <see cref="IsCurrent"/> ile ayıklanır). Zaman dışarıdan verilir.
/// </summary>
public sealed class FrameGate<T> where T : class
{
    public static readonly TimeSpan StuckAfter = TimeSpan.FromSeconds(15);

    private readonly Lock _lock = new();
    private long _ticket;
    private bool _busy;
    private DateTime _since;
    private T? _pending;

    public bool IsBusy { get { lock (_lock) return _busy; } }

    /// <summary>Kare şimdi okunabilirse bilet (&gt;0) döner; meşgulse 0 döner ve kare "son atlanan" olarak saklanır.</summary>
    public long TryBegin(T frame, DateTime now)
    {
        lock (_lock)
        {
            if (_busy) { _pending = frame; return 0; }
            _busy = true;
            _since = now;
            _pending = null;
            return ++_ticket;
        }
    }

    /// <summary>Okuma <see cref="StuckAfter"/>'dan uzun sürüyorsa bırakır; sonraki kare yeni okumayı başlatabilir.</summary>
    public bool AbandonIfStuck(DateTime now)
    {
        lock (_lock)
        {
            if (!_busy || now - _since < StuckAfter) return false;
            _busy = false;
            _ticket++; // eski okumanın bileti geçersiz
            return true;
        }
    }

    /// <summary>Bu bilet hâlâ geçerli okumaya mı ait (bırakılmamış / sıfırlanmamış)?</summary>
    public bool IsCurrent(long ticket)
    {
        lock (_lock) return _busy && ticket == _ticket;
    }

    /// <summary>
    /// Okuma bitti. Bilet geçersizse (bırakılmıştı) false döner, bir şey yapılmaz. Geçerliyse ve okuma sürerken kare
    /// atlanmışsa o kare hemen başlatılır (<paramref name="next"/> + yeni bilet), yoksa kapı açılır.
    /// </summary>
    public bool Finish(long ticket, DateTime now, out T? next, out long nextTicket)
    {
        lock (_lock)
        {
            next = null;
            nextTicket = 0;
            if (!_busy || ticket != _ticket) return false;
            if (_pending is null) { _busy = false; return true; }
            next = _pending;
            _pending = null;
            _since = now;
            nextTicket = ++_ticket;
            return true;
        }
    }

    public void Reset()
    {
        lock (_lock) { _busy = false; _pending = null; _ticket++; }
    }
}

/// <summary>
/// Altyazı kırpıntısı boş okununca (ama görüntü değiştiyse) her 3. ardışık boş okumada bir "derin" okuma yapılır:
/// büyütülmüş varyant (Analiz §5.3). Yalnız görüntü değişen karelerin boş okumaları sayılır.
/// </summary>
public sealed class DeepReadPolicy
{
    public const int Every = 3;
    private int _empties;

    /// <returns>Vazgeçmeden önce derin okuma denensin mi.</returns>
    public bool Record(bool frameChanged, bool empty)
    {
        if (!frameChanged) return false;
        if (!empty) { _empties = 0; return false; }
        _empties++;
        return _empties % Every == 0;
    }

    public void Reset() => _empties = 0;
}
