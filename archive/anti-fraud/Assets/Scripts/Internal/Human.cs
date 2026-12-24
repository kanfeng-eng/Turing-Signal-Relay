using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Profiling;

//人物状态
public enum State
{
    None,
    Walk,
    Defraud,
    AntiFraud,
    Publicity,//宣讲
    CloseCombat,//普通攻击
    HoldShield,//持盾
    Dizziness,//眩晕
    ThrustingSlash,//突刺
    SheatheSwordOfThrusting,//突刺的收刀
    SheatheSword,//收刀后摇
    Resurgence,//复活
    ThrowMolotovCocktails,//扔燃烧瓶
    PlaceMine,//地雷
    PlaceTrap,//陷阱
    BuildWall,//搭墙
    Shoot,//射击
    ElectricShock,//触电
}

public enum HumanType
{
    crime,
    police,
}

public enum Direction
{
    up,
    down,
    left,
    right,
}

public enum DamageType
{
    normal,
    shieldBlock,//盾格挡
    closeCombatBlock,//近战招架
}

public abstract class Human : MonoBehaviour
{
    //避免重复多次移动
    public State state;

    public bool stateIsChange = false;
    public abstract float GetMoveSpeed();
    //移速上限
    public const float moveSpeedLimit = 4;

    //自身位置
    public Vector2Int selfPosition = new Vector2Int(11, 11);
    public abstract double GetInteractSpeed();
    //交互速度上限
    public const double interactSpeedLimit = 3;

    //自身朝向
    public Direction orientation;

    //交互正负（警察正 小偷负）
    public double interactSign;

    //血量
    public int blood = 10;
    public abstract int GetBloodMax();

    //生命上限的上限
    public const int bloodMaxLimit = 12;
    //获取攻击力数值
    public abstract int GetDamage();

    //攻击伤害上限
    public  const int damageLimit = 5;

    //序号
    protected int order = 0;

    //类型
    protected HumanType type;

    //复活时间
    protected const float resurgenceTime = 3;

    //这一帧是否调整方向
    bool isChangeOrientation = false;

    //触电时间
    //public int electricShockTime = 0;

    //是否有格挡伤害的护盾
    //public bool haveShield = false;

    public abstract int GetMineCount();
    public abstract void MineCountDecline(int count);
    //上限
    public const int mineCountLimit = 2;
    //地雷冷却
    public const double mineCooldown = 5;
    //地雷伤害
    public const int mineDamage = 10;

    public abstract int GetTrapCount();
    public abstract void TrapCountDecline(int count);
    //上限
    public const int trapCountLimit = 2;
    //陷阱冷却
    public const double trapCooldown = 5;
    //陷阱伤害
    public const int trapDamage = 2;
    //陷阱眩晕时间
    public const int trapDizzinessTime = 2;

    public abstract int GetMolotovCocktailsCount();
    public abstract int MolotovCocktailsCountDecline(int count);

    public const int molotovCocktailsLimit = 2;

    public const double molotovCocktailsRange = 40;//

    public const int molotovCocktailsBurningTime = 5;

    public double burningTime = 0;



    //眩晕时间
    public double dizzinessTime = 0;

    public bool IsStateIegal() => !(stateIsChange == true || state == State.Walk || state == State.Dizziness || state == State.SheatheSword || state == State.SheatheSwordOfThrusting || state == State.ThrustingSlash || state == State.Resurgence);

    private void Update()
    {
        stateIsChange = false;
        isChangeOrientation = false;
        GetBook();
        GetWeaponBag();
        GetBurningDamage();
        GetTrapAndMine();
        Judge();
        if (state == State.Dizziness || state == State.ThrustingSlash || state == State.SheatheSword || state == State.Resurgence)
            return;

        SetOrientation();
        
        if (state != State.Walk && isChangeOrientation == false)
        {
            Move();
        }
        else//移动中保证没有任何别的操作
        {
            //Debug.LogWarning("please wait for end of moving");
            return;
        }

        Action();

        switch (orientation)
        {
            case Direction.up:
                transform.rotation = Quaternion.Euler(0, -90, 0);
                break;
            case Direction.down:
                transform.rotation = Quaternion.Euler(0, 90, 0);
                break;
            case Direction.right:
                transform.rotation = Quaternion.identity;
                break;
            case Direction.left:
                transform.rotation = Quaternion.Euler(0, 180, 0);
                break;
        }

    }

    //行为放在这里
    public virtual void Action()
    {
        return;
    }

    //每帧都需要判定的放在这里
    public virtual void Judge()
    {
        //血量降至0 回家
        if(blood <= 0)
        {
            StartCoroutine(ResurgenceCoroutine()); 
        }


        return;
    }

    //复活
    protected virtual IEnumerator ResurgenceCoroutine()
    {
        state = State.Resurgence;
        blood = GetBloodMax();
        double time = resurgenceTime;
        while (time > 0)
        {
            state = State.Resurgence;
            blood = GetBloodMax();
            burningTime = 0;
            time -= Time.deltaTime;
            transform.position = new Vector3(selfPosition.x, transform.position.y, selfPosition.y);
            yield return new WaitForEndOfFrame();
        }
        blood = GetBloodMax();
        burningTime = 0;
        state = State.None;
    }


    public void GetDamage(int damage, DamageType damageType)
    {
        blood -= TrueDamage(damage, damageType);
        Debug.Log(TrueDamage(damage, damageType));
    }

    public void GetBurningDamage()
    {
        if(burningTime > 1)
        {
            GetDamage(1, DamageType.normal);
            burningTime = 0;
        }
    }

    public virtual int TrueDamage(int damage, DamageType damageType)
    {
        if (damageType == DamageType.closeCombatBlock || state == State.Resurgence)
            return 0;
        return damage;
    }

    public virtual void SetAttributes(int x, int y, int order)
    {
        //位置信息
        selfPosition.x = x;
        selfPosition.y = y;
        transform.position = new Vector3(selfPosition.x, 1, selfPosition.y);
        //序号信息
        this.order = order;
    }
    //获取当前状态
    public State GetState() => state;
    public HumanType GetHumanType() => type;
    public Vector2Int GetPosition() => selfPosition;
    public double GetNormalInteractSpeed() => interactSign * GetInteractSpeed();

    protected abstract void Move();
    
    //判断移动
    public void Move(Direction direction, int distance)
    {
        if (IsStateIegal() == false)
        {
            return;
        }

        if (state == State.Walk)
        {
            return;
        }
        else
        {
            SetOrientation(direction);
            switch (direction)
            {
                case Direction.up:
                    transform.rotation = Quaternion.Euler(0, -90, 0);
                    break;
                case Direction.down:
                    transform.rotation = Quaternion.Euler(0, 90, 0);
                    break;
                case Direction.right:
                    transform.rotation = Quaternion.identity;
                    break;
                case Direction.left:
                    transform.rotation = Quaternion.Euler(0, 180, 0);
                    break;
            }
            switch (direction)
            {
                case Direction.up:
                    StartCoroutine(Move(new Vector3(-1, 0, 0) * distance));
                    break;
                case Direction.down:
                    StartCoroutine(Move(new Vector3(1, 0, 0) * distance));
                    break;
                case Direction.left:
                    StartCoroutine(Move(new Vector3(0, 0, -1) * distance));
                    break;
                case Direction.right:
                    StartCoroutine(Move(new Vector3(0, 0, 1) * distance));
                    break;

            }
            
        }
    }

    private IEnumerator Move(Vector3 direct)
    {
        //yield return new WaitForEndOfFrame();
        //获得目标位置
        Vector3 target = transform.position + direct;

        //保证不要走到草地或者走出去
        if (Map.IsLegal(target.x, target.z) == true && GameManager.Instance.map[(int)target.x, (int)target.z].type != LocationType.Grass)
        {
            //特殊位置与大道不互通
            if (GameManager.Instance.map[(int)transform.position.x, (int)transform.position.z].type == LocationType.Special && GameManager.Instance.map[(int)target.x, (int)target.z].type == LocationType.Road)
            {
                yield break;
            }
            if(GameManager.Instance.map[(int)transform.position.x, (int)transform.position.z].type == LocationType.Road && GameManager.Instance.map[(int)target.x, (int)target.z].type == LocationType.Special)
            {
                yield break;
            }
            if(GameManager.Instance.map[(int)target.x, (int)target.z].GetWallInfo() == true)
            {
                yield break;
            }

            //锁定 保证不会再移动
            state = State.Walk;
            stateIsChange = true;

            //走到结束移动
            while (Vector3.Distance(target, transform.position) > 0.1f)
            {
                transform.position += direct * GetMoveSpeed() * Time.deltaTime;
                selfPosition.x = (int)Math.Round(transform.position.x);
                selfPosition.y = (int)Math.Round(transform.position.z);
                yield return new WaitForEndOfFrame();
            }

            //结束移动状态
            state = State.None;
            //矫正一下位置
            transform.position = target;
            selfPosition.x = (int)target.x;
            selfPosition.y = (int)target.z;


        }
        else if(Map.IsLegal(target.x, target.z) == false)
        {
            Debug.LogWarning("you can not get out of map");
        }


        yield return null;
    }

    //吃技能书
    protected void GetBook()
    {
        if (GameManager.Instance.map[selfPosition.x, selfPosition.y].GetBookInfo() == true)
        {
            //技能书消失
            GameManager.Instance.map[selfPosition.x, selfPosition.y].SetBook(false);
            //获得技能
            GetSkill();
        }
    }
    //吃武器包
    protected void GetWeaponBag()
    {
        if (GameManager.Instance.map[selfPosition.x, selfPosition.y].GetWeaponBagInfo() == true)
        {
            //技能书消失
            GameManager.Instance.map[selfPosition.x, selfPosition.y].SetWeaponBag(false);
            //获得技能
            GetWeapon();
        }
    }


    protected void GetTrapAndMine()
    {
        Location tempLoc = GameManager.Instance.map[selfPosition.x, selfPosition.y];
        if (tempLoc.haveMine == true && tempLoc.mineCooldown == 0)
        {
            GetDamage(tempLoc.mineDamage, DamageType.normal);
            tempLoc.mineDamage = 0;
            tempLoc.haveMine = false;
        }

        if(tempLoc.haveTrap == true)
        {
            GetDamage(tempLoc.trapDamage, DamageType.normal);
            tempLoc.trapDamage = 0;
            if(blood > 0)
            {
                state = State.Dizziness;
                transform.position = new Vector3(selfPosition.x, transform.position.y, selfPosition.y);
                dizzinessTime = tempLoc.trapDizzinessTime;
                StartCoroutine(DizzinessCoroutine());
            }
            tempLoc.haveTrap = false;
        }
    }

    IEnumerator DizzinessCoroutine()
    {
        Vector2Int vector2Int = selfPosition;
        Vector3 vector3 = transform.position;
        while (dizzinessTime > 0 && state != State.Resurgence)
        {
            state = State.Dizziness;
            selfPosition = vector2Int;
            transform.position = vector3;
            dizzinessTime -= Time.deltaTime;
            yield return new WaitForEndOfFrame();
        }
        state = State.None;
    }

    //获得提升
    protected abstract void GetSkill();
    protected abstract void GetWeapon();
    //近战攻击 用于切眩晕为主
    public void CloseCombatAttack()
    {
        if (IsStateIegal() == false)
        {
            return;
        }
        StartCoroutine(CloseCombatAttackCoroutine());
    }

    //近战攻击仅能攻击到面前一格的敌人
    IEnumerator CloseCombatAttackCoroutine()
    {
        state = State.CloseCombat;
        stateIsChange = true;
        //开始动作
        yield return new WaitForSeconds(0.5f);
        //在第五秒开始判定伤害
        Human[] attackTarget;
        int index = 0;
        //获取所有攻击目标
        Vector2Int attackTargetPos = selfPosition + GameManager.directionVec2[(int)orientation];
        //判断是否有格挡或者举盾
        bool isShieldBlocked = false;
        bool isCloseCombatBlocked = false;
        if (type == HumanType.crime)
        {
            attackTarget = new Police[GameManager.Instance.policeArray.Length];
            //获得攻击范围内所有敌方目标
            foreach(Police police in GameManager.Instance.policeArray)
            {
                if (police.selfPosition == attackTargetPos)
                {
                    //数组存数据
                    attackTarget[index++] = police;
                    if (GameManager.directionVec2[(int)police.orientation] + GameManager.directionVec2[(int)orientation] == Vector2Int.zero)
                    {
                        //Debug.Log("here");
                        //只要举盾都会进入冷却
                        if (police.state == State.HoldShield)
                        {
                            police.ShieldBlock(GetDamage());
                            isShieldBlocked = true;
                        }
                        if (police.state == State.CloseCombat)
                        {
                            police.CloseCombatBlock();
                            isCloseCombatBlocked = true;
                        }
                    }
                }
            }
        }
        else
        {
            attackTarget = new Crime[GameManager.Instance.crimeArray.Length];
            //获得攻击范围内所有敌方目标
            foreach (Crime crime in GameManager.Instance.crimeArray)
            {
                if (crime.selfPosition == attackTargetPos)
                {
                    //数组存数据
                    attackTarget[index++] = crime;
                    if (GameManager.directionVec2[(int)crime.orientation] + GameManager.directionVec2[(int)orientation] == Vector2Int.zero)
                    {
                        Debug.Log("here");
                        if (crime.state == State.CloseCombat)
                        {
                            crime.CloseCombatBlock();
                            isCloseCombatBlocked = true;
                        }
                    }
                }
            }
        }


        DamageType damageType = DamageType.normal;
        //被格挡则无后摇
        if (isCloseCombatBlocked == true)
        {
            damageType = DamageType.closeCombatBlock;
            CloseCombatBlock();
        }
        else if (isShieldBlocked == true)
        {
            damageType = DamageType.shieldBlock;
        }


        for (int i = 0; i < index; i++)
        {
            Debug.Log(damageType.ToString());
            attackTarget[i].GetDamage(GetDamage(), damageType);
        }

        //有墙撞墙
        if (GameManager.Instance.map[attackTargetPos.x, attackTargetPos.y].GetWallInfo() == true)
        {
            GameManager.Instance.map[attackTargetPos.x, attackTargetPos.y].wallBlood -= GetDamage();
        }

        if (damageType == DamageType.normal || index == 0)
        {
            state = State.SheatheSword;
            stateIsChange = true;
            yield return new WaitForSeconds(0.5f);

        }
        state = State.None;
        


    }

    //建墙堵路

    public abstract void SetOrientation();
    public void SetOrientation(Direction direction)
    {
        orientation = direction;
        isChangeOrientation = true;
    }

    public void CloseCombatBlock()
    {

    }

    
    public void PlaceMine()
    {
        if (IsStateIegal() == false)
        {
            return;
        }
        StartCoroutine(PlaceMineCoroutine());
    }

    IEnumerator PlaceMineCoroutine()
    {
        
        //有库存
        if (GetMineCount() == 0)
            yield break;

        Location targetLoc = GameManager.Instance.map[selfPosition.x, selfPosition.y];
        //不能有地雷
        if (targetLoc.haveMine == true)
            yield break;

        state = State.PlaceMine;
        stateIsChange = true;
        MineCountDecline(1);
        yield return new WaitForSeconds(0.5f);
        if (state != State.PlaceMine)
            yield break;
        state = State.None;
        
        targetLoc.haveMine = true;
        targetLoc.mineCooldown = mineCooldown;
        targetLoc.mineDamage = mineDamage;
        
    }
    //放陷阱
    public void PlaceTrap()
    {
        if (IsStateIegal() == false)
        {
            return;
        }
        StartCoroutine (PlaceTrapCoroutine());
    }

    IEnumerator PlaceTrapCoroutine()
    {
        
        //有库存
        if (GetTrapCount() == 0)
            yield break;


        Location targetLoc = GameManager.Instance.map[selfPosition.x, selfPosition.y];
        //不能有地雷
        if (targetLoc.haveTrap == true)
            yield break;

        state = State.PlaceTrap;
        stateIsChange = true;

        TrapCountDecline(1);
        yield return new WaitForSeconds(0.5f);
        if(state != State.PlaceTrap)
            yield break;
        state = State.None;
        
        targetLoc.haveTrap = true;
        targetLoc.trapCooldown = trapCooldown;
        targetLoc.trapDamage = trapDamage;
        targetLoc.trapDizzinessTime = trapDizzinessTime;
    }


    public void ThrowMolotovCocktails(int x, int y)
    {
        if (IsStateIegal() == false)
        {
            return;
        }
        //Debug.Log("throw");
        StartCoroutine(ThrowMolotovCocktailsCoroutine(x, y));
    }

    IEnumerator ThrowMolotovCocktailsCoroutine(int x, int y)
    {
        if (GetMolotovCocktailsCount() == 0)
            yield break;

        if(Vector2Int.Distance(new Vector2Int(x, y), selfPosition) > molotovCocktailsRange)
            yield break;

        state = State.ThrowMolotovCocktails;
        stateIsChange = true;

        MolotovCocktailsCountDecline(1);
        yield return new WaitForSeconds(0.5f);

        if (state != State.ThrowMolotovCocktails)
        {
            BurnLocation(selfPosition.x, selfPosition.y);
            yield break;
        }

        state = State.None;
        yield return new WaitForSeconds(1);//飞行时间
        BurnLocation(x, y);

    }

    private void BurnLocation(int x, int y)
    {
        for (int i = -1; i <= 1; i++)
            for (int j = -1; j <= 1; j++) 
            {
                if(Map.IsLegal(x + i, y + j) == false)
                    continue;
                else if((i == j) ^ (i + j == 0))
                    continue;
                else
                {
                    GameManager.Instance.map[x + i, y + j].isBurning = true;
                    GameManager.Instance.map[x + i, y + j].burningTime = molotovCocktailsBurningTime;
                }
                    
            }
    }
}
