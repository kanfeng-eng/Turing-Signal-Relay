using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Assertions.Must;
using static UnityEngine.GraphicsBuffer;

public class Crime : Human
{
    //移动速度全队共享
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

    public override int MolotovCocktailsCountDecline(int count) => molotovCocktailsCount -= count;


    //突刺冷却时间
    public double thrustingSlashTime = 0;
    //突刺时间间隔
    public static double thrustingSlashInterval = 10;
    //突刺时间间隔最小值
    public const double thrustingSlashIntervalLimit = 8;
    //突刺的距离
    public static int thrustingSlashDistance = 3;
    //突刺的距离限制
    public const int thrustingSlashDistanceLimit = 5;
    //突刺速度
    public const int thrustingSlashSpeed = 15;

    private enum Skill
    {
        moveSpeed,
        interactSpeed,
        damageImprove,
        bloodMaxImprove,
        thrustingSlashIntervalDecline,
        thrustingSlashDistanceImprove,
    }

    private enum Weapon
    {
        mine,
        trap,
        molotovCocktails,
    }

    public void Defraud(int npcOrder)
    {
        if (IsStateIegal() == false)
        {
            return;
        }

        Debug.Log("defraud npc " + npcOrder);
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

        //开始行骗
        GameManager.Instance.npcArray[npcOrder].interactCrime[order] = this;
        state = State.Defraud;
        stateIsChange = true;
    }

    public override void Action()
    {
        if(Input.GetKeyDown(KeyCode.W))
        {
            for(int i = 0; i < Map.NPCCount; i++)
            {
                if(selfPosition + new Vector2Int(-1 ,0) == GameManager.Instance.npcArray[i].GetNPCPosition())
                {
                    Defraud(i);
                    break;
                }
            }
        }

        if (Input.GetKeyDown(KeyCode.S))
        {
            for (int i = 0; i < Map.NPCCount; i++)
            {
                if (selfPosition + new Vector2Int(1, 0) == GameManager.Instance.npcArray[i].GetNPCPosition())
                {
                    Defraud(i);
                    break;
                }
            }
        }

        if (Input.GetKeyDown(KeyCode.A))
        {
            for (int i = 0; i < Map.NPCCount; i++)
            {
                if (selfPosition + new Vector2Int(0, -1) == GameManager.Instance.npcArray[i].GetNPCPosition())
                {
                    Defraud(i);
                    break;
                }
            }
        }

        if (Input.GetKeyDown(KeyCode.D))
        {
            for (int i = 0; i < Map.NPCCount; i++)
            {
                if (selfPosition + new Vector2Int(0, 1) == GameManager.Instance.npcArray[i].GetNPCPosition())
                {
                    Defraud(i);
                    break;
                }
            }
        }

        if(Input.GetKeyDown(KeyCode.Q))
        {
            ThrustingSlash(orientation);
        }


        if (Input.GetKeyDown(KeyCode.R))
        {
            CloseCombatAttack();
        }
    }

    protected override void GetSkill()
    {
        //技能总数
        const int skillCount = 6;
        //可用技能数
        int index = 0;
        //统计可用技能
        Skill[] skillsForSelect = new Skill[skillCount];

        //没超过速度上限
        if (moveSpeed < moveSpeedLimit)
        {
            skillsForSelect[index++] = Skill.moveSpeed;
        }
        if (interactSpeed < interactSpeedLimit)
        {
            skillsForSelect[index++] = Skill.interactSpeed;
        }
        if (damage < damageLimit)
        {
            skillsForSelect[index++] = Skill.damageImprove;
        }
        if (bloodMax < bloodMaxLimit)
        {
            skillsForSelect[index++] = Skill.bloodMaxImprove;
        }
        if (thrustingSlashDistance < thrustingSlashDistanceLimit)
        {
            skillsForSelect[index++] = Skill.thrustingSlashDistanceImprove;
        }
        if (thrustingSlashInterval > thrustingSlashIntervalLimit)
        {
            skillsForSelect[index++] = Skill.thrustingSlashIntervalDecline;
        }

        //随机一个技能
        if (index == 0)
        {
            DebugUIManager.Instance.CrimeDebugString("所有技能已达最大等级");
        }
        else
        {
            int randomNum = UnityEngine.Random.Range(0, index);
            switch (skillsForSelect[randomNum])
            {
                case Skill.moveSpeed:
                    moveSpeed += 0.5f;
                    // 按要求修改 Debug 格式和内容
                    DebugUIManager.Instance.CrimeDebugString("匪方移速 + 0.5");
                    //DebugUIManager.Instance.CrimeDebugString("匪方当前移速为 " + moveSpeed.ToString("F1"));
                    break;
                case Skill.interactSpeed:
                    interactSpeed += 0.5f;
                    // 按要求修改 Debug 格式和内容
                    DebugUIManager.Instance.CrimeDebugString("匪方诈骗速度 + 0.5");
                    //DebugUIManager.Instance.CrimeDebugString("匪方当前诈骗速度为 " + interactSpeed.ToString("F1"));
                    break;
                case Skill.damageImprove:
                    damage += 1;
                    // 按要求修改 Debug 格式和内容
                    DebugUIManager.Instance.CrimeDebugString("匪方攻击力 + 1");
                    //DebugUIManager.Instance.CrimeDebugString("匪方当前攻击力为 " + damage.ToString()); // 假设 damage 是 int
                    break;
                case Skill.bloodMaxImprove:
                    bloodMax += 1;
                    blood += 1;
                    // 按要求修改 Debug 格式和内容
                    DebugUIManager.Instance.CrimeDebugString("匪方生命上限 + 1");
                    //DebugUIManager.Instance.CrimeDebugString("匪方当前生命上限为 " + bloodMax.ToString()); // blood也更新了，放在一起
                    break;
                case Skill.thrustingSlashDistanceImprove:
                    thrustingSlashDistance += 1;
                    // 按要求修改 Debug 格式和内容
                    DebugUIManager.Instance.CrimeDebugString("匪方冲刺距离 + 1");
                    //DebugUIManager.Instance.CrimeDebugString("匪方当前冲刺距离为 " + thrustingSlashDistance.ToString());
                    break;
                case Skill.thrustingSlashIntervalDecline:
                    thrustingSlashInterval -= 1;
                    // 按要求修改 Debug 格式和内容
                    DebugUIManager.Instance.CrimeDebugString("匪方冲刺间隔 - 1s");
                    //DebugUIManager.Instance.CrimeDebugString("匪方当前冲刺间隔为 " + thrustingSlashInterval.ToString());
                    break;
            }
        }
    }

    protected override void GetWeapon()
    {
        //技能总数
        const int weaponCount = 3;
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

        //随机一个技能
        if (index == 0)
        {
            DebugUIManager.Instance.CrimeDebugString("所有武器已达最大上限");
        }
        else
        {
            int randomNum = UnityEngine.Random.Range(0, index);
            switch (weaponsForSelect[randomNum])
            {
                case Weapon.mine:
                    mineCount += 1;
                    // 按要求修改 Debug 格式和内容
                    DebugUIManager.Instance.CrimeDebugString("匪方获得地雷数量 + 1");
                    //DebugUIManager.Instance.CrimeDebugString("匪方当前地雷数量为 " + mineCount.ToString());
                    break;
                case Weapon.trap:
                    trapCount += 1;
                    // 按要求修改 Debug 格式和内容
                    DebugUIManager.Instance.CrimeDebugString("匪方获得陷阱数量 + 1");
                    //DebugUIManager.Instance.CrimeDebugString("匪方当前陷阱数量为 " + trapCount.ToString());
                    break;
                case Weapon.molotovCocktails:
                    molotovCocktailsCount += 1;
                    // 按要求修改 Debug 格式和内容
                    DebugUIManager.Instance.CrimeDebugString("匪方获得燃烧瓶数量 + 1");
                    //DebugUIManager.Instance.CrimeDebugString("匪方当前燃烧瓶数量为 " + molotovCocktailsCount.ToString());
                    break;

            }
        }
    
    }

    protected override void Move()
    {
        //按wasd移动
        if (Input.GetKeyDown(KeyCode.W) && orientation == Direction.up)
        {
            Move(Direction.up, 1);
        }

        if (Input.GetKeyDown(KeyCode.A) && orientation == Direction.left)
        {
            Move(Direction.left, 1);
        }

        if (Input.GetKeyDown(KeyCode.S) && orientation == Direction.down)
        {
            Move(Direction.down, 1);
        }

        if (Input.GetKeyDown(KeyCode.D) && orientation == Direction.right)
        {
            Move(Direction.right, 1);
        }
    }

    private void Start()
    {
        thrustingSlashTime = thrustingSlashInterval;
    }

    public override void Judge()
    {
        base.Judge();
        JudgeThrustingSlash();
    }

    //用于读秒
    public void JudgeThrustingSlash()
    {
        if (thrustingSlashTime > 0)
            thrustingSlashTime -= Time.deltaTime;
        if (thrustingSlashTime < 0)
            thrustingSlashTime = 0;
    }
    //复活
    protected override IEnumerator ResurgenceCoroutine()
    {
        transform.position = new Vector3(Map.row - 1 - order % 2, transform.position.y, Map.col - 1 - order / 2);
        selfPosition = new Vector2Int(Map.row - 1 - order % 2, Map.col - 1 - order / 2);
        
        yield return base.ResurgenceCoroutine();
        thrustingSlashTime = thrustingSlashInterval;
    }

    public override void SetAttributes(int x, int y, int order)
    {
        base.SetAttributes(x, y, order);
        //改名字
        transform.name = "crime " + (char)(order + '0');
        //设置父级

        //设置交互方向
        interactSign = -1;
        //设置种类
        type = HumanType.crime;
    }

    public void ThrustingSlash(Direction dir)
    {
        if (IsStateIegal() == false)
        {
            return;
        }

        if (thrustingSlashTime == 0)
        {
            Debug.Log("thrusting slash distance " + thrustingSlashDistance);
            StartCoroutine(ThrustingSlashCoroutine(dir));
        }
        else
        {
            Debug.Log("thrusting slash is in CD");
        }
        
    }

    //突刺
    IEnumerator ThrustingSlashCoroutine(Direction direction)
    {
        orientation = direction;
        Vector2Int resultVec2 = selfPosition;
        Vector3 resultVec3 = transform.position;
        int distance = 0;
        for(int i = 0; i < thrustingSlashDistance; i++)
        {
            Vector2Int tempVec2 = resultVec2 + GameManager.directionVec2[(int)direction];
            Vector3 tempVec3 = resultVec3 + GameManager.directionVec3[(int)direction];
            //出界停
            if (Map.IsLegal(tempVec2.x, tempVec2.y) == false) 
                break;
            //草地停
            if (GameManager.Instance.map[tempVec2.x, tempVec2.y].type == LocationType.Grass)
                break;
            //有墙停
            if (GameManager.Instance.map[tempVec2.x, tempVec2.y].GetWallInfo() == true)
                break;
            //有敌人停
            bool stop = false;
            //Debug.Log(GameManager.Instance.policeArray.Length);
            for(int j = 0; j < GameManager.Instance.policeArray.Length; j++)
            {
                if (GameManager.Instance.policeArray[j].selfPosition == tempVec2)
                {
                    stop = true;
                    break;
                }
            }
            if(stop == true)
                break;

            resultVec2 = tempVec2;
            resultVec3 = tempVec3;
            distance = i;
        }

        //切换状态
        if(distance >= 0)
        {
            state = State.ThrustingSlash;
            stateIsChange = true;
        }
            

        double time = 0;
        while (time < distance / (double)thrustingSlashSpeed && Vector3.Distance(resultVec3, transform.position) > 0.1f)
        {
            //Debug.Log(time);
            transform.position += GameManager.directionVec3[(int)direction] * thrustingSlashSpeed * Time.deltaTime;
            selfPosition.x = (int)Math.Round(transform.position.x);
            selfPosition.y = (int)Math.Round(transform.position.z);
            time += Time.deltaTime;
            yield return new WaitForEndOfFrame();
        }


        //矫正一下位置
        transform.position = resultVec3;
        selfPosition.x = (int)resultVec3.x;
        selfPosition.y = (int)resultVec3.z;

        bool isShieldBlocked = false;
        bool isCloseCombatBlocked = false;
        Police[] attackTarget = new Police[3];
        int index = 0;
        Vector2Int attackPos = selfPosition + GameManager.directionVec2[(int)direction];
        //造成伤害
        foreach (Police police in GameManager.Instance.policeArray)
        {
            if(police.selfPosition == attackPos)
            {
                //数组存数据
                attackTarget[index++] = police;
                if(GameManager.directionVec2[(int)police.orientation] + GameManager.directionVec2[(int)direction] == Vector2Int.zero)
                {
                    Debug.Log("here");
                    //只要举盾都会进入冷却
                    if(police.state == State.HoldShield)
                    {
                        police.ShieldBlock(damage * 2);
                        isShieldBlocked = true;
                    }
                    if(police.state == State.CloseCombat)
                    {
                        police.CloseCombatBlock();
                        isCloseCombatBlocked = true;
                    }
                }
            }
        }
        DamageType damageType = DamageType.normal;
        //被格挡则无后摇
        if(isCloseCombatBlocked == true)
        {
            damageType = DamageType.closeCombatBlock;
        }
        else if(isShieldBlocked == true)
        {
            damageType = DamageType.shieldBlock;
        }
        
        for (int i = 0; i < index; i++)
        {
            Debug.Log(damageType.ToString());
            attackTarget[i].GetDamage(damage * 2, damageType);
        }

        //有墙撞墙
        if (Map.IsLegal(attackPos.x, attackPos.y) == true && GameManager.Instance.map[attackPos.x, attackPos.y].GetWallInfo() == true)
        {
            GameManager.Instance.map[attackPos.x, attackPos.y].wallBlood -= damage * 2;
        }

        if(damageType == DamageType.normal)
        {
            state = State.SheatheSwordOfThrusting;
            stateIsChange = true;
            yield return new WaitForSeconds(1);
            
        }
        thrustingSlashTime = thrustingSlashInterval;
        state = State.None;
    }

    //设定自身方向
    public override void SetOrientation()
    {
        if (Input.GetKeyDown(KeyCode.W) && orientation != Direction.up)
        {
            SetOrientation(Direction.up);
        }

        if (Input.GetKeyDown(KeyCode.A) && orientation != Direction.left)
        {
            SetOrientation(Direction.left);
        }

        if (Input.GetKeyDown(KeyCode.S) && orientation != Direction.down)
        {
            SetOrientation(Direction.down);
        }

        if (Input.GetKeyDown(KeyCode.D) && orientation != Direction.right)
        {
            SetOrientation(Direction.right);
        }
    }
}
