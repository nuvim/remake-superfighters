using Superfighters.Physics.Box2D;

namespace Superfighters.Core.Simulation;

/// <summary>
/// 1:1 port of Code/Data/BodyData.as and BodyDataExplosiveBarrel.as.
/// Attached via PhysicsBodyTag.Payload to dynamic/destructible Box2D bodies.
/// </summary>
public class BodyData
{
    public const int DamageImpact = 0;
    public const int DamageFire = 1;
    public const int DamageBullet = 2;
    public const int DamageExplosion = 3;

    public double Hp { get; set; }
    public double MaxHp { get; set; }
    public double ResistanceImpact { get; set; } = 1.0;
    public double ResistanceFire { get; set; } = 1.0;
    public double ResistanceBullet { get; set; } = 1.0;
    public double ResistanceExplosion { get; set; } = 1.0;
    public bool Indestructible { get; set; }

    public bool DrawHitBox { get; set; }
    public bool DrawCloudBox { get; set; }
    public bool DrawShapeMC { get; set; } = true;

    public bool PlayerBounce { get; set; }
    public bool PlayerFragile { get; set; }
    public bool IsGlass { get; set; }
    public bool Kickable { get; set; }
    public double KickPower { get; set; }
    public bool KickWeightCalculation { get; set; }
    public bool CanGibb { get; set; }
    public bool CanCrush { get; set; }
    public double CrushDamage { get; set; }

    public bool CanBlockExplosions { get; set; }
    public bool AffectedByExplosions { get; set; }
    public bool CanBlockFire { get; set; }
    public bool CanBurn { get; set; }
    public bool CanCarryFire { get; set; }
    public bool CanSmoke { get; set; }
    public bool CanKnockDownPlayer { get; set; } = true;
    public int PlayerCoverLevel { get; set; }
    public bool BulletTransparent { get; set; }
    public bool AimTransparent { get; set; }
    public bool LaserTransparent { get; set; }
    public bool LaserVisibleOnObject { get; set; }
    public bool OnlyBurnWhileWake { get; set; }
    public double FireLifeSpan { get; set; }
    public int Strength { get; set; } = 10;
    public bool InPortal { get; set; }
    public bool ThroughPortal { get; set; }
    public bool IsElevator { get; set; }
    public bool IsExplosive { get; set; }
    public bool IsExplosiveBarrel { get; set; }
    public bool TriggersExplosion { get; set; }
    public string FireBurstType { get; set; } = string.Empty;
    public string WreckType { get; set; } = string.Empty;
    public bool IsWeaponDrop { get; set; }
    public bool IsThrowable { get; set; }
    public bool IsMolotov { get; set; }
    public bool IsGrenade { get; set; }
    public bool IsDebris { get; set; }
    public bool Destroyed { get; set; }
    public bool QueuedForDestruction { get; set; }
    public int LastDamageType { get; protected set; }

    private bool _objectOnFire;
    public bool ObjectOnFire
    {
        get => _objectOnFire;
        set
        {
            _objectOnFire = value;
            if (_objectOnFire) ObjectSmokeGrade = 0;
        }
    }

    public int ObjectSmokeGrade { get; set; }
    public int VisualFrame { get; set; } = 1;
    public double VisualAlpha { get; set; } = 1.0;
    public string PremadeType { get; set; } = string.Empty;
    public string MaterialType { get; set; } = "WOOD";
    public string SpriteFolder { get; set; } = string.Empty;
    public string DestroySound { get; set; } = string.Empty;
    public List<string> DebrisTypes { get; set; } = new();
    public double ObjectTimer { get; set; }
    public double[] UserValues { get; set; } = new double[4];

    public B2Body? Body { get; set; }
    public Action<B2Body>? QueueDestroyCallback { get; set; }
    public Action<B2Body>? OnDestruction { get; set; }
    public Action<B2Body, double>? UpdateFunction { get; set; }

    // For explosive barrels / gascans (BodyDataExplosiveBarrel.as:16-54)
    private bool _explosiveTriggered;
    private double _explosiveFuse;

    public BodyData(
        double hp = 50,
        double resistanceImpact = 1.0,
        double resistanceFire = 1.0,
        double resistanceBullet = 1.0,
        double resistanceExplosion = 1.0,
        bool indestructible = false)
    {
        Hp = hp;
        MaxHp = hp;
        ResistanceImpact = resistanceImpact;
        ResistanceFire = resistanceFire;
        ResistanceBullet = resistanceBullet;
        ResistanceExplosion = resistanceExplosion;
        Indestructible = indestructible;
    }

    public void SetResistance(double impact = 1.0, double fire = 1.0, double bullet = 1.0, double explosion = 1.0)
    {
        ResistanceImpact = impact;
        ResistanceFire = fire;
        ResistanceBullet = bullet;
        ResistanceExplosion = explosion;
        if (Body?.UserData != null)
        {
            Body.UserData.ResistanceFire = fire;
        }
    }

    public void ForceDestruction()
    {
        if (Destroyed) return;
        Hp = 0;
        if (IsExplosiveBarrel)
        {
            TriggerExplosiveDelay();
            return;
        }
        EnqueueDestruction();
    }

    public void ApplyBulletDamage(double amount)
    {
        LastDamageType = DamageBullet;
        ApplyDamage(amount * ResistanceBullet);
    }

    public void ApplyFireDamage(double amount)
    {
        LastDamageType = DamageFire;
        ApplyDamage(amount * ResistanceFire);
    }

    public void ApplyExplosionDamage(double amount)
    {
        LastDamageType = DamageExplosion;
        ApplyDamage(amount * ResistanceExplosion);
    }

    public void ApplyImpactDamage(double amount)
    {
        LastDamageType = DamageImpact;
        ApplyDamage(amount * ResistanceImpact);
    }

    protected virtual void ApplyDamage(double dmg)
    {
        if (Indestructible || Destroyed || dmg <= 0) return;
        Hp -= dmg;
        if (Hp <= 0)
        {
            Hp = 0;
            if (IsExplosiveBarrel)
            {
                TriggerExplosiveDelay();
            }
            else
            {
                EnqueueDestruction();
            }
        }
    }

    private void TriggerExplosiveDelay()
    {
        // AS3: BodyDataExplosiveBarrel.as:19-31 — switches to frame 2, explodes after 1 tick of gameSpeed
        if (_explosiveTriggered) return;
        _explosiveTriggered = true;
        VisualFrame = 2;
        _explosiveFuse = 0;
        UpdateFunction = (body, gameSpeed) =>
        {
            _explosiveFuse += gameSpeed;
            if (_explosiveFuse >= 1.0)
            {
                EnqueueDestruction();
            }
        };
    }

    private void EnqueueDestruction()
    {
        if (QueuedForDestruction || Destroyed || Body == null) return;
        QueuedForDestruction = true;
        QueueDestroyCallback?.Invoke(Body);
    }
}
