using JetBrains.Annotations;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class Police : Human
{
    //移动速度
    public static float moveSpeed = 2;
    public override float GetMoveSpeed() => moveSpeed;

    public static double interactSpeed = 1;
    public override double GetInteractSpeed() => interactSpeed;

    public static int bloodMax = 10;
    public override int GetBloodMax() => bloodMax;

    public static int damage = 3;
    public override int GetDamage() => damage;

    public static int mineCount = 0;
    public override int GetMineCount() => mineCount;

    public override void MineCountDecline(int count) => mineCount -= count;

    public static int trapCount = 0;
    public override int GetTrapCount() => trapCount;

    public override void TrapCountDecline(int count) => trapCount -= count;
    //燃烧瓶
    public static int molotovCocktailsCount = 10;
    public override int GetMolotovCocktailsCount() => molotovCocktailsCount;

    public override int MolotovCocktailsCountDecline(int count) => molotovCocktailsCount-= count;



    //冷却时间（用于读秒）
    public double publicityTime = 0;
    //冷却时间（常数可变）
    public static double publicityInterval = 10;
    //最短间隔
    public const double publicityIntervalLimit = 8;
    //持续时间(常数不变）
    public static double publicityDuration = 5;
    //宣传范围
    public static double publicityRange = 1;
    //最大范围
    public const double publicityRangeLimit = 2.9;
    //宣讲效率
    public double publicityEffective = 0;
    //盾时间
    public double shieldTime = 0;
    //盾冷却
    public static double shieldIntervalReduction = 0;
    //盾最短时间间隔
    public const double shieldIntervalReductionLimit = 2;
    //盾减伤
    public static int shieldDamageReduction = 4;
    //盾减伤上限
    public const int shieldDamageReductionLimit = 8;
    //墙的数量
    public static int wallCount = 4;
    //墙数量上限
    public const int wallCountLimit = 3;
    



    public GameObject templateRing;
    public GameObject selfRing;
    private enum Skill
    {
        moveSpeed,//移速 每次+0.5
        interactSpeed,//交互速度 会影响单体和范围反诈效率 +0.5
        bloodMaxImprove,//生命上限 +1
        damageImprove,//伤害提升 +1
        publicityIntervalDecline,//宣讲间隔缩短 +0.5
        publicityRangeImprove,//宣讲范围提升 已写好
        shieldIntervalReductionImprove,//盾使用间隔缩短 +0.5
        shieldDamageReductionImprove,//盾的减伤效果 +1
    }

    private enum Weapon
    {
        mine,
        trap,
        molotovCocktails,
        wall,
    }

    public void AntiFraud(int npcOrder)
    {
        if (stateIsChange == true || state == State.Walk || state == State.Dizziness || state == State.SheatheSword || state == State.SheatheSwordOfThrusting || state == State.ThrustingSlash || state == State.Resurgence)
        {
            return;
        }
        Debug.Log("anti-fraud npc " + npcOrder);
        if (npcOrder >= Map.NPCCount)
        {
            return;
        }

        if (Vector2Int.Distance(GameManager.Instance.npcArray[npcOrder].GetNPCPosition(), selfPosition) != 1)
            return;
        else
        {
            if (GameManager.directionVec2[(int)orientation] != GameManager.Instance.npcArray[npcOrder].GetNPCPosition() - selfPosition)
            {
                for (int i = 0; i < 4; i++)
                {
                    if (GameManager.directionVec2[i] == GameManager.Instance.npcArray[npcOrder].GetNPCPosition() - selfPosition)
                        orientation = (Direction)i;
                }
            }
        }

        //开始反诈
        GameManager.Instance.npcArray[npcOrder].interactPolice[order] = this;
        state = State.AntiFraud;
        stateIsChange = true;
    }

    //范围宣传
    public void Publicity()
    {
        if (stateIsChange == true || state == State.Walk || state == State.Dizziness || state == State.SheatheSword || state == State.SheatheSwordOfThrusting || state == State.ThrustingSlash || state == State.Resurgence)
        {
            return;
        }
        if (state != State.Publicity && publicityTime == 0)
        {
            Debug.Log("range: " +  publicityRange);
            state = State.Publicity;
            stateIsChange = true;
            publicityTime = publicityDuration;
            selfRing.GetComponent<Ring>().SummonCircle(publicityRange, transform.position);
            for (int i = 0; i < Map.NPCCount; i++)
            {
                GameManager.Instance.npcArray[i].interactPolice[order] = this;
            }
        }
        else
        {
            Debug.LogWarning("publicity is in CD or is doing now");
        }
    }

    public void JudgeShield()
    {
        if(shieldTime > 0)
            shieldTime -= Time.deltaTime;
        if (shieldTime < 0)
            shieldTime = 0;
    }
    public void JudgePublicity()
    {
        if(state == State.Publicity)
        {
            publicityEffective += Time.deltaTime / publicityDuration;
        }
        else
        {
            publicityEffective = 0;
        }

        if (publicityTime > 0)
        {
            publicityTime -= Time.deltaTime;
        }
        else
        {
            publicityTime = 0;
        }
        //如果不在宣传 直接关掉圈
        if (state != State.Publicity)
        {
            if (selfRing.GetComponent<Ring>().lineRenderer.enabled == true)
            {
                selfRing.GetComponent<Ring>().ShutCircle();
                publicityTime = publicityInterval;
            }
                
            return;
        }
            

        if(publicityTime <= 0)
        {
            //开始时间间隔读秒
            state = State.None;
            publicityTime = publicityInterval;
            selfRing.GetComponent<Ring>().ShutCircle();
        }


        for(int i = 0; i < Map.NPCCount; i++)
        {
            //设定npc目标
            if(Vector2Int.Distance(GameManager.Instance.npcArray[i].GetNPCPosition(), selfPosition) <= publicityRange)
                if (GameManager.Instance.npcArray[i].interactPolice[order] == null)
                {
                    GameManager.Instance.npcArray[i].interactPolice[order] = this;
                }
        }
    }

    public double GetPublicitySpeed() => interactSign * interactSpeed * publicityEffective;
    
    public override void Judge()
    {
        base.Judge();
        JudgePublicity();
        JudgeShield();
    }

    public override void Action()
    {
        
        //交互
        if (Input.GetKeyDown(KeyCode.UpArrow))
        {
            for (int i = 0; i < Map.NPCCount; i++)
            {
                if (selfPosition + new Vector2Int(-1, 0) == GameManager.Instance.npcArray[i].GetNPCPosition())
                {
                    AntiFraud(i);
                    break;
                }
            }
        }

        if (Input.GetKeyDown(KeyCode.DownArrow))
        {
            for (int i = 0; i < Map.NPCCount; i++)
            {
                if (selfPosition + new Vector2Int(1, 0) == GameManager.Instance.npcArray[i].GetNPCPosition())
                {
                    AntiFraud(i);
                    break;
                }
            }
        }

        if (Input.GetKeyDown(KeyCode.LeftArrow))
        {
            for (int i = 0; i < Map.NPCCount; i++)
            {
                if (selfPosition + new Vector2Int(0, -1) == GameManager.Instance.npcArray[i].GetNPCPosition())
                {
                    AntiFraud(i);
                    break;
                }
            }
        }

        if (Input.GetKeyDown(KeyCode.RightArrow))
        {
            for (int i = 0; i < Map.NPCCount; i++)
            {
                if (selfPosition + new Vector2Int(0, 1) == GameManager.Instance.npcArray[i].GetNPCPosition())
                {
                    AntiFraud(i);
                    break;
                }
            }
        }

        if(Input.GetKeyDown(KeyCode.Space))
        {
            Debug.Log("publicity");
            Publicity();
        }

        if(Input.GetKeyDown(KeyCode.Backspace))
        {
            Debug.Log("shield");
            RaiseShield();
        }
        if (Input.GetKeyDown(KeyCode.P))
        {
            BuildWall();
        }

        if (Input.GetMouseButtonDown(0))
        {
            // 2. 从鼠标位置发射一条射线
            Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);
            RaycastHit hit;

            // 3. 检查射线是否击中了任何碰撞体
            // 注意：要被击中，游戏世界中的物体需要有 Collider 组件
            if (Physics.Raycast(ray, out hit))
            {
                // RaycastHit 包含射线击中点的信息

                // 获取射线击中点的世界坐标 (x, y, z)
                Vector3 hitPoint = hit.point;

                ThrowMolotovCocktails((int)hitPoint.x, (int)hitPoint.z);
                
            }
            // else
            // {
            //     Debug.Log("未点击到任何带有碰撞体的物体。");
            // }
        }
    }

    protected override void GetSkill()
    {
        //技能总数上限
        const int skillCount = 8;
        //可用技能索引
        int index = 0;
        //统计可用技能数组
        Skill[] skillsForSelect = new Skill[skillCount];

        //移速技能判断（未达上限时加入可选列表）
        if (moveSpeed < moveSpeedLimit)
        {
            skillsForSelect[index++] = Skill.moveSpeed;
        }

        //交互速度技能判断
        if (interactSpeed < interactSpeedLimit)
        {
            skillsForSelect[index++] = Skill.interactSpeed;
        }

        //生命上限技能判断（假设存在生命上限变量bloodMaxLimit）
        if (bloodMax < bloodMaxLimit)
        {
            skillsForSelect[index++] = Skill.bloodMaxImprove;
        }

        //伤害提升技能判断（假设存在伤害上限变量damageLimit）
        if (damage < damageLimit)
        {
            skillsForSelect[index++] = Skill.damageImprove;
        }

        //宣讲间隔技能判断（当前间隔大于下限则可缩短）
        if (publicityInterval > publicityIntervalLimit)
        {
            skillsForSelect[index++] = Skill.publicityIntervalDecline;
        }

        //宣讲范围技能判断
        if (publicityRange < publicityRangeLimit)
        {
            skillsForSelect[index++] = Skill.publicityRangeImprove;
        }

        //盾使用间隔技能判断（假设存在盾间隔上限变量shieldIntervalLimit）
        if (shieldIntervalReduction < shieldIntervalReductionLimit)
        {
            skillsForSelect[index++] = Skill.shieldIntervalReductionImprove;
        }

        //盾减伤效果技能判断（假设存在盾减伤上限变量shieldDamageReductionLimit）
        if (shieldDamageReduction < shieldDamageReductionLimit)
        {
            skillsForSelect[index++] = Skill.shieldDamageReductionImprove;
        }



        //随机选择可用技能
        if (index == 0)
        {
            DebugUIManager.Instance.PoliceDebugString("所有技能已达最大等级");
        }
        else
        {
            //从可用技能中随机选择一个
            int randomNum = UnityEngine.Random.Range(0, index);
            switch (skillsForSelect[randomNum])
            {
                case Skill.moveSpeed:
                    moveSpeed += 0.5f;
                    DebugUIManager.Instance.PoliceDebugString("警方移速 + 0.5");
                    //DebugUIManager.Instance.PoliceDebugString("警方当前移速为 " + Police.moveSpeed.ToString("F1"));
                    break;
                case Skill.interactSpeed:
                    interactSpeed += 0.5;
                    DebugUIManager.Instance.PoliceDebugString("警方反诈速度 + 0.5");
                    //DebugUIManager.Instance.PoliceDebugString("警方当前交互速度为 " + interactSpeed.ToString("F1")); // 假设 interactSpeed 是 float/double 类型
                    break;
                case Skill.bloodMaxImprove:
                    bloodMax += 1;
                    DebugUIManager.Instance.PoliceDebugString("警方生命上限 + 1");
                    //DebugUIManager.Instance.PoliceDebugString("警方当前生命上限为 " + bloodMax.ToString()); // 假设 bloodMax 是 int 类型
                    break;
                case Skill.damageImprove:
                    damage += 1;
                    DebugUIManager.Instance.PoliceDebugString("警方攻击力 + 1");
                    //DebugUIManager.Instance.PoliceDebugString("警方当前攻击力为 " + damage.ToString()); // 假设 damage 是 int 类型
                    break;
                case Skill.publicityIntervalDecline:
                    publicityInterval -= 1;
                    DebugUIManager.Instance.PoliceDebugString("警方宣讲间隔 - 1s");
                    //DebugUIManager.Instance.PoliceDebugString("警方当前宣讲间隔为 " + publicityInterval.ToString()); // 假设 publicityInterval 是 int/float 类型
                    break;
                case Skill.publicityRangeImprove:
                    if (publicityRange < 2)
                    {
                        publicityRange += 0.5;
                        DebugUIManager.Instance.PoliceDebugString("警方宣讲范围 + 0.5");
                        //DebugUIManager.Instance.PoliceDebugString("警方当前宣讲范围为 " + publicityRange.ToString("F1"));
                    }
                    else
                    {
                        publicityRange += 0.9;
                        DebugUIManager.Instance.PoliceDebugString("警方宣讲范围 + 0.9");
                        //DebugUIManager.Instance.PoliceDebugString("警方当前宣讲范围为 " + publicityRange.ToString("F1"));
                    }
                    break;
                case Skill.shieldIntervalReductionImprove:
                    shieldIntervalReduction += 0.5;
                    DebugUIManager.Instance.PoliceDebugString("警方护盾间隔缩短 + 0.5s");
                    //DebugUIManager.Instance.PoliceDebugString("警方当前护盾间隔缩短 " + shieldIntervalReduction.ToString("F1"));
                    break;
                case Skill.shieldDamageReductionImprove:
                    shieldDamageReduction += 1;
                    DebugUIManager.Instance.PoliceDebugString("警方护盾减伤 + 1");
                    //DebugUIManager.Instance.PoliceDebugString("警方当前护盾减伤为 " + shieldDamageReduction.ToString()); // 假设 shieldDamageReduction 是 int/float 类型
                    break;
            }
        }
    }

    protected override void GetWeapon()
    {
        //技能总数
        const int weaponCount = 4;
        //可用技能数
        int index = 0;
        //统计可用技能
        Weapon[] weaponsForSelect = new Weapon[weaponCount];

        //没超过速度上限
        if (mineCount < mineCountLimit)
        {
            weaponsForSelect[index++] = Weapon.mine;
        }
        if (trapCount < trapCountLimit)
        {
            weaponsForSelect[index++] = Weapon.trap;
        }
        if (molotovCocktailsCount < molotovCocktailsLimit)
        {
            weaponsForSelect[index++] = Weapon.molotovCocktails;
        }
        if(wallCount < wallCountLimit)
        {
            weaponsForSelect[index++] = Weapon.wall;
        }

        //随机一个技能
        if (index == 0)
        {
            DebugUIManager.Instance.PoliceDebugString("所有武器已达最大上限");
        }
        else
        {
            int randomNum = UnityEngine.Random.Range(0, index);
            switch (weaponsForSelect[randomNum])
            {
                case Weapon.mine:
                    mineCount += 1;
                    DebugUIManager.Instance.PoliceDebugString("警方获得地雷数量 + 1");
                    //DebugUIManager.Instance.PoliceDebugString("警方当前地雷数量为 " + mineCount.ToString());
                    break;
                case Weapon.trap:
                    trapCount += 1;
                    DebugUIManager.Instance.PoliceDebugString("警方获得陷阱数量 + 1");
                    //DebugUIManager.Instance.PoliceDebugString("警方当前陷阱数量为 " + trapCount.ToString());
                    break;
                case Weapon.molotovCocktails:
                    molotovCocktailsCount += 1;
                    DebugUIManager.Instance.PoliceDebugString("警方获得燃烧瓶数量 + 1");
                    //DebugUIManager.Instance.PoliceDebugString("警方当前燃烧瓶数量为 " + molotovCocktailsCount.ToString());
                    break;
                case Weapon.wall:
                    wallCount += 1;
                    DebugUIManager.Instance.PoliceDebugString("警方获得墙体数量 + 1");
                    //DebugUIManager.Instance.PoliceDebugString("警方当前墙体数量为 " + wallCount.ToString());
                    break;

            }
        }
    }

    protected override void Move()
    {
        //按wasd移动
        if (Input.GetKeyDown(KeyCode.UpArrow) && orientation == Direction.up)
        {
            Move(Direction.up, 1);
        }

        if (Input.GetKeyDown(KeyCode.LeftArrow) && orientation == Direction.left)
        {
            Move(Direction.left, 1);
        }

        if (Input.GetKeyDown(KeyCode.DownArrow) && orientation == Direction.down)
        {
            Move(Direction.down, 1);
        }

        if (Input.GetKeyDown(KeyCode.RightArrow) && orientation == Direction.right)
        {
            Move(Direction.right, 1);
        }
    }

    //复活
    protected override IEnumerator ResurgenceCoroutine()
    {
        transform.position = new Vector3((int)(order % 2), transform.position.y, (int)(order / 2));
        selfPosition = new Vector2Int(order % 2, order / 2);
        
        yield return base.ResurgenceCoroutine();
        publicityTime = publicityInterval;
        shieldTime = 0;
    }

    private void Start()
    {
        selfRing = Instantiate(templateRing);
        selfRing.GetComponent<Ring>().ShutCircle();
        publicityTime = publicityInterval;
    }
    
    //设置属性
    public override void SetAttributes(int x, int y, int order)
    {
        base.SetAttributes(x, y, order);
        //改名字
        transform.name = "police " + (char)(order + '0');
        //设置父级

        //设置交互方向
        interactSign = 1;
        //设置种类
        type = HumanType.police;
    }

    //设置朝向
    public override void SetOrientation()
    {
        if (Input.GetKeyDown(KeyCode.UpArrow) && orientation != Direction.up)
        {
            SetOrientation(Direction.up);
        }

        if (Input.GetKeyDown(KeyCode.LeftArrow) && orientation != Direction.left)
        {
            SetOrientation(Direction.left);
        }

        if (Input.GetKeyDown(KeyCode.DownArrow) && orientation != Direction.down)
        {
            SetOrientation(Direction.down);
        }

        if (Input.GetKeyDown(KeyCode.RightArrow) && orientation != Direction.right)
        {
            SetOrientation(Direction.right);
        }
    }
    //伤害计算
    public override int TrueDamage(int damage, DamageType damageType)
    {
        if (damageType == DamageType.shieldBlock)
            return damage >= shieldDamageReduction ? damage - shieldDamageReduction : 0;
        return base.TrueDamage(damage, damageType);
    }

    //举盾
    public void RaiseShield()
    {
        if (IsStateIegal() == false)
        {
            return;
        }
        if (shieldTime > 0)
        {
            DebugUIManager.Instance.PoliceDebugString("shield is in CD");
            return;
        }
            
        state = State.HoldShield;
        stateIsChange = true;
    }

    public void ShieldBlock(int damage)
    {
        state = State.None;
        //盾会进入格挡的伤害相应比例的冷却
        int shieldInterval = Math.Min(damage, shieldDamageReduction) * 2;
        //冷却时间减去“冷却时间缩减”效果
        shieldTime = shieldInterval - shieldIntervalReduction;
        Debug.Log("time : " + shieldTime);
    }

    public void BuildWall()
    {
        Debug.Log("try build");
        if (IsStateIegal() == false)
        {
            return;
        }

        StartCoroutine(BuildWallCoroutine(orientation));
    }

    IEnumerator BuildWallCoroutine(Direction direction)
    {
        int x = selfPosition.x + GameManager.directionVec2[(int)direction].x;
        int y = selfPosition.y + GameManager.directionVec2[(int)direction].y;
        if (Map.IsLegal(x, y) == false)
            yield break;
        Location targetLoc = GameManager.Instance.map[x, y];
        Vector2Int targetPos = new Vector2Int(x, y);
        //必须是直道
        if (targetLoc.GetLocationDetailType() != LocationDetailType.StraightRoad)
            yield break;
        //必须距离为1
        if (Vector2Int.Distance(selfPosition, targetPos) != 1)
            yield break;
        //必须没人
        foreach (Police police in GameManager.Instance.policeArray)
            if (police.selfPosition == targetPos)
                yield break;
        foreach (Crime crime in GameManager.Instance.crimeArray)
            if (crime.selfPosition == targetPos)
                yield break;
        //有库存
        if (wallCount == 0)
            yield break;

        //调整方向
        //if (GameManager.directionVec2[(int)orientation] != targetPos - selfPosition)
        //{
        //    for (int i = 0; i < 4; i++)
        //    {
        //        if (GameManager.directionVec2[i] == targetPos - selfPosition)
        //            orientation = (Direction)i;
        //    }
        //}
        Debug.Log("build wall : " + wallCount);
        state = State.BuildWall;
        stateIsChange = true;

        targetLoc.haveWall = true;
        targetLoc.wallBlood = 1;
        wallCount -= 1;

        for (int i = 2; i <= 5; i++)
        {
            yield return new WaitForSeconds(1);
            if (state != State.BuildWall || GameManager.directionVec2[(int)orientation] != targetPos - selfPosition || Vector2Int.Distance(selfPosition, targetPos) != 1)
                yield break;
            targetLoc.wallBlood = i;
        }
        state = State.None;



    }

}
