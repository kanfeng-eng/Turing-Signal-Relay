//需要unity打开unsafe
using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public unsafe struct PoliceMapInfo
{
    public double gameTime;
    //地图数据
    public fixed int map[Map.row * Map.col];
    //警方公有数据
    public double moveSpeed;//移速
    public double interactSpeed;//交互速度
    public double publicityInterval;//宣讲间隔
    public double publicityDuration;//宣讲进行时间
    public double publicityRange;//宣讲范围
    public double shieldIntervalDecline;//盾格挡后时间间隔的减少量
    public int shieldDamageReduction;//盾的减伤效果
    public int bloodMax;//血量上限
    public int damage;//伤害
    //新加的
    public int wallCount;
    public int mineCount;
    public int trapCount;
    public int molotovCocktailsCount;
    public int policeScore;
    public int crimeScore;
    public int npcCount;
    //警察数据
    public fixed int police[GameManager.policeAmount];
    //匪的数据
    public fixed int crime[GameManager.crimeAmount];
    //npc数据
    public fixed int npc[Map.NPCLimit];
    //警的其他独立数据
    public fixed double policePublicityTime[GameManager.policeAmount];
    public fixed double policeShieldTime[GameManager.policeAmount];



}
//委托:移动
public delegate void PoliceMoveDelegate(int order, int dir, int distance);
public delegate void PoliceAntiFraudDelegate(int order, int npcOrder);
public delegate void PoliceCloseCombatDelegate(int order, int dir);
public delegate void PolicePublicityDelegate(int order);
public delegate void PoliceBuildWallDelegate(int order, int dir);
public delegate void PoliceRaiseShieldDelegate(int order, int dir);
public delegate void PolicePlaceMineDelegate(int order);
public delegate void PolicePlaceTrapDelegate(int order);
public delegate void PoliceThrowMolotovCocktailsDelegate(int order, int x, int y);
public delegate void PoliceDebugDoubleDelegate(double d);
public delegate void PoliceDebugStringDelegate([MarshalAs(UnmanagedType.LPStr)]string s);

public class BridgeForPolice : MonoBehaviour
{
    private const string DLL_NAME = "PoliceAI";
    private PoliceMapInfo mapInfo;
    private PoliceMoveDelegate moveDelegate;//保持委托引用
    private PoliceAntiFraudDelegate antiFraudDelegate;
    private PoliceCloseCombatDelegate closeCombatDelegate;
    private PolicePublicityDelegate publicityDelegate;
    private PoliceBuildWallDelegate buildWallDelegate;
    private PoliceRaiseShieldDelegate raiseShieldDelegate;
    private PolicePlaceMineDelegate placeMineDelegate;
    private PolicePlaceTrapDelegate placeTrapDelegate;
    private PoliceThrowMolotovCocktailsDelegate throwMolotovCocktailsDelegate;
    private PoliceDebugDoubleDelegate debugDoubleDelegate;
    private PoliceDebugStringDelegate debugStringDelegate;
    

    public void Move(int order, int dir, int distance)
    {
        GameManager.Instance.policeArray[order].Move((Direction)dir, distance);
    }
    
    public void AntiFraud(int order, int npcOrder)
    {
        GameManager.Instance.policeArray[order].AntiFraud(npcOrder);
    }

    public void CloseCombat(int order, int dir)
    {
        GameManager.Instance.policeArray[order].SetOrientation((Direction)dir);
        GameManager.Instance.policeArray[order].CloseCombatAttack();
    }
    public void Publicity(int order)
    {
        GameManager.Instance.policeArray[order].Publicity();
    }
    public void RaiseShield(int order, int dir)
    {
        GameManager.Instance.policeArray[order].SetOrientation((Direction)dir);
        GameManager.Instance.policeArray[order].RaiseShield();
    }

    public void BuildWall(int order, int dir)
    {
        GameManager.Instance.policeArray[order].SetOrientation((Direction)dir);
        GameManager.Instance.policeArray[order].BuildWall();
    }
    public void PlaceMine(int order)
    {
        GameManager.Instance.policeArray[order].PlaceMine();
    }
    public void PlaceTrap(int order)
    {
        GameManager.Instance.policeArray[order].PlaceTrap();
    }
    public void ThrowMolotovCocktails(int order, int x, int y)
    {
        GameManager.Instance.policeArray[order].ThrowMolotovCocktails(x, y);
    }

    public void DebugDouble(double d)
    {
        Debug.Log("PoliceAI Debug : " + d);
        DebugUIManager.Instance.PoliceDebugString("PoliceAI Debug : " + d);
    }

    public void DebugString(string s)
    {
        Debug.Log("PoliceAI Debug : " + s);
        DebugUIManager.Instance.PoliceDebugString("PoliceAI Debug : " + s);
    }

    [DllImport(DLL_NAME)]
    private static extern void UpdatePerFrame();

    [DllImport(DLL_NAME)]
    private static extern void TransmitInfo(ref PoliceMapInfo mapInfo);

    [DllImport(DLL_NAME)]
    private static extern void SetMoveCallback(PoliceMoveDelegate callback);

    [DllImport(DLL_NAME)]
    private static extern void SetAntiFraudCallback(PoliceAntiFraudDelegate callback);

    [DllImport(DLL_NAME)]
    private static extern void SetCloseCombatCallback(PoliceCloseCombatDelegate callback);

    [DllImport(DLL_NAME)]
    private static extern void SetPublicityCallback(PolicePublicityDelegate callback);

    [DllImport(DLL_NAME)]
    private static extern void SetBuildWallCallback(PoliceBuildWallDelegate callback);

    [DllImport(DLL_NAME)]
    private static extern void SetRaiseShieldCallback(PoliceRaiseShieldDelegate callback);

    [DllImport(DLL_NAME)]
    private static extern void SetPlaceMineCallback(PolicePlaceMineDelegate callback);

    [DllImport(DLL_NAME)]
    private static extern void SetPlaceTrapCallback(PolicePlaceTrapDelegate callback);

    [DllImport(DLL_NAME)]
    private static extern void SetThrowMolotovCocktailsCallback(PoliceThrowMolotovCocktailsDelegate callback);

    [DllImport(DLL_NAME)]
    private static extern void SetDebugDoubleCallback(PoliceDebugDoubleDelegate callback);

    [DllImport(DLL_NAME)]
    private static extern void SetDebugStringCallback(PoliceDebugStringDelegate callback);

    private void Start()
    {
        // 1. 创建委托实例并保持引用，防止被垃圾回收
        moveDelegate = Move;
        antiFraudDelegate = AntiFraud;
        closeCombatDelegate = CloseCombat;
        publicityDelegate = Publicity;
        raiseShieldDelegate = RaiseShield;
        buildWallDelegate = BuildWall;
        placeMineDelegate = PlaceMine;
        placeTrapDelegate = PlaceTrap;
        throwMolotovCocktailsDelegate = ThrowMolotovCocktails;
        debugDoubleDelegate = DebugDouble;
        debugStringDelegate = DebugString;
        // 2. 注册给 C++
        SetMoveCallback(moveDelegate);
        SetAntiFraudCallback(antiFraudDelegate);
        SetCloseCombatCallback(closeCombatDelegate);
        SetPublicityCallback(publicityDelegate);
        SetBuildWallCallback(buildWallDelegate);
        SetRaiseShieldCallback(raiseShieldDelegate);
        SetPlaceMineCallback(placeMineDelegate);
        SetPlaceTrapCallback(placeTrapDelegate);
        SetThrowMolotovCocktailsCallback(throwMolotovCocktailsDelegate);
        SetDebugDoubleCallback(debugDoubleDelegate);
        SetDebugStringCallback(debugStringDelegate);
    }

    private void Update()
    {
        UpdateMapInfo();
        TransmitInfo(ref mapInfo);
        UpdatePerFrame();
    }

    private unsafe void InitialMapInfo()
    {
        mapInfo = new PoliceMapInfo();
    }

    private unsafe void UpdateMapInfo()
    {
        //如果是空的就初始化一下
        if (mapInfo.Equals(default(PoliceMapInfo)))
            InitialMapInfo();
        //游戏时间
        mapInfo.gameTime = Time.time;

        fixed (int* mapPtr = mapInfo.map)
        {
            for (int i = 0; i < Map.row; i++)
                for (int j = 0; j < Map.col; j++)
                {
                    Location tempLoc = GameManager.Instance.map[i, j];
                    // |type|wallbLood|npcOrder * 2 如果没有就是99|book|bag|burning|
                    mapPtr[i * Map.col + j] =
                        (int)Math.Pow(10, 6) +
                        tempLoc.GetLocationType() * (int)Math.Pow(10, 5) +
                         (tempLoc.GetWallInfo() == true ? tempLoc.GetWallBlood() : 0) * (int)Math.Pow(10, 4) +
                         (tempLoc.GetNpcInfo() == true ? tempLoc.GetNpcOrder() : 99) * (int)Math.Pow(10, 2) +
                         (tempLoc.GetBookInfo() == true ? 1 : 0) * 4 +
                         (tempLoc.GetWeaponBagInfo() == true ? 1 : 0) * 2 +
                         (tempLoc.GetBurningInfo() == true ? 1 : 0);

                }
        }

        fixed(int * policePtr = mapInfo.police)
        {
            for(int i = 0; i < GameManager.policeAmount; i++)
            {
                if (i < GameManager.Instance.policeArray.Length)
                {
                    Police tempPol = GameManager.Instance.policeArray[i];
                    //|x|y|blood|state
                    policePtr[i] =
                        (int)Math.Pow(10, 8) +
                        tempPol.GetPosition().x * (int)Math.Pow(10, 6) +
                        tempPol.GetPosition().y * (int)Math.Pow(10, 4) +
                        tempPol.blood * (int)Math.Pow(10, 2) +
                        (int)tempPol.state;
                }
                else
                {
                    policePtr[i] = 0;
                }
            }
        }

        fixed (int* crimePtr = mapInfo.crime)
        {
            for (int i = 0; i < GameManager.crimeAmount; i++)
            {
                if (i < GameManager.Instance.crimeArray.Length)
                {
                    // 注意：假设您的 GameManager.Instance.crimeArray 存储的是 Crime 对象
                    Crime tempCrime = GameManager.Instance.crimeArray[i];

                    // |x|y|blood|state
                    // 注意：这里保留了原始的打包逻辑，假设 Crime 对象也有 GetPosition(), blood, state 等方法/属性。
                    crimePtr[i] =
                        (int)Math.Pow(10, 8) +
                        tempCrime.GetPosition().x * (int)Math.Pow(10, 6) +
                        tempCrime.GetPosition().y * (int)Math.Pow(10, 4) +
                        tempCrime.blood * (int)Math.Pow(10, 2) +
                        (int)tempCrime.state;
                }
                else
                {
                    crimePtr[i] = 0;
                }
            }
        }

        fixed (int* npcPtr = mapInfo.npc)
        {
            for (int i = 0; i < Map.NPCLimit; i++)
            {
                if (i < Map.NPCCount)
                {
                    NPC npc = GameManager.Instance.npcArray[i];

                    // |x|y|blood|state
                    // 注意：这里保留了原始的打包逻辑，假设 Crime 对象也有 GetPosition(), blood, state 等方法/属性。
                    npcPtr[i] =
                        (int)Math.Pow(10, 8) +
                        (int)npc.npcType * (int)Math.Pow(10,7) +
                        npc.GetNPCOrder() * (int)Math.Pow(10, 6) +
                        npc.selfPosition.x * (int)Math.Pow(10, 4) +
                        npc.selfPosition.y * (int)Math.Pow(10, 2) +
                        (int)npc.antiFraudAwareness;
                }
                else
                {
                    npcPtr[i] = 0;
                }
            }
        }

        //共有数据
        mapInfo.moveSpeed = Police.moveSpeed;
        mapInfo.interactSpeed = Police.interactSpeed;
        mapInfo.publicityInterval = Police.publicityInterval;
        mapInfo.publicityDuration = Police.publicityDuration;
        mapInfo.publicityRange = Police.publicityRange;
        mapInfo.shieldIntervalDecline = Police.shieldIntervalReduction;
        mapInfo.shieldDamageReduction = Police.shieldDamageReduction;
        mapInfo.bloodMax = Police.bloodMax;
        mapInfo.damage = Police.damage;
        mapInfo.wallCount = Police.wallCount;
        mapInfo.mineCount = Police.mineCount;
        mapInfo.trapCount = Police.trapCount;
        mapInfo.molotovCocktailsCount = Police.molotovCocktailsCount;
        mapInfo.policeScore = GameManager.policeScore;
        mapInfo.crimeScore = GameManager.crimeScore;
        mapInfo.npcCount = Map.NPCCount;

        fixed (double* policePublicityTimePtr = mapInfo.policePublicityTime)
        {
            for (int i = 0; i < GameManager.policeAmount; i++)
            {
                if (i < GameManager.Instance.policeArray.Length)
                {
                    Police tempPol = GameManager.Instance.policeArray[i];
                    policePublicityTimePtr[i] = tempPol.publicityTime;
                }
                else
                {
                    policePublicityTimePtr[i] = 0;
                }
            }
        }

        fixed (double* policeShieldTimePtr = mapInfo.policeShieldTime)
        {
            for (int i = 0; i < GameManager.policeAmount; i++)
            {
                if (i < GameManager.Instance.policeArray.Length)
                {
                    Police tempPol = GameManager.Instance.policeArray[i];
                    policeShieldTimePtr[i] = tempPol.shieldTime;
                }
                else
                {
                    policeShieldTimePtr[i] = 0;
                }
            }
        }

    }

}
