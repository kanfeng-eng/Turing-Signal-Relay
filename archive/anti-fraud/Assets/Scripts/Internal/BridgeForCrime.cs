//需要unity打开unsafe
using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public unsafe struct CrimeMapInfo
{
    public double gameTime;
    //地图数据
    public fixed int map[Map.row * Map.col];
    //警方公有数据
    public double moveSpeed;//移速
    public double interactSpeed;//交互速度
    public double thrustingSlashInterval;//突刺间隔
    public int thrustingSlashDistance;//突击距离
    public int bloodMax;//血量上限
    public int damage;//伤害
    //新加的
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
    //匪的其他独立数据
    public fixed double crimeThrustingSlashTime[GameManager.crimeAmount];



}
//委托:移动
public delegate void CrimeMoveDelegate(int order, int dir, int distance);
public delegate void CrimeDefraudDelegate(int order, int npcOrder);
public delegate void CrimeCloseCombatDelegate(int order, int dir);
public delegate void CrimeThrustingSlashDelegate(int order, int dir);
public delegate void CrimePlaceMineDelegate(int order);
public delegate void CrimePlaceTrapDelegate(int order);
public delegate void CrimeThrowMolotovCocktailsDelegate(int order, int x, int y);
public delegate void CrimeDebugDoubleDelegate(double d);
public delegate void CrimeDebugStringDelegate([MarshalAs(UnmanagedType.LPStr)] string s);
public class BridgeForCrime : MonoBehaviour
{
    private const string DLL_NAME = "CrimeAI"; // 假设匪徒 AI DLL 名称为 CrimeAI
    private CrimeMapInfo mapInfo;

    // 保持委托引用，防止被垃圾回收
    private CrimeMoveDelegate moveDelegate;
    private CrimeDefraudDelegate defraudDelegate;
    private CrimeCloseCombatDelegate closeCombatDelegate;
    private CrimeThrustingSlashDelegate thrustingSlashDelegate;
    private CrimePlaceMineDelegate placeMineDelegate;
    private CrimePlaceTrapDelegate placeTrapDelegate;
    private CrimeThrowMolotovCocktailsDelegate throwMolotovCocktailsDelegate;
    private CrimeDebugDoubleDelegate debugDoubleDelegate;
    private CrimeDebugStringDelegate debugStringDelegate;


    // =================================================================
    // C# 委托回调方法 (DLL 调用 C#)
    // =================================================================

    public void Move(int order, int dir, int distance)
    {
        GameManager.Instance.crimeArray[order].Move((Direction)dir, distance);
    }

    public void Defraud(int order, int npcOrder)
    {
        GameManager.Instance.crimeArray[order].Defraud(npcOrder);
    }

    public void CloseCombat(int order, int dir)
    {
        GameManager.Instance.crimeArray[order].SetOrientation((Direction)dir);
        GameManager.Instance.crimeArray[order].CloseCombatAttack();
    }

    public void ThrustingSlash(int order, int dir)
    {
        GameManager.Instance.crimeArray[order].SetOrientation((Direction)dir);
        GameManager.Instance.crimeArray[order].ThrustingSlash((Direction)dir);
    }

    public void PlaceMine(int order)
    {
        GameManager.Instance.crimeArray[order].PlaceMine();
    }

    public void PlaceTrap(int order)
    {
        GameManager.Instance.crimeArray[order].PlaceTrap();
    }

    public void ThrowMolotovCocktails(int order, int x, int y)
    {
        GameManager.Instance.crimeArray[order].ThrowMolotovCocktails(x, y);
    }

    public void DebugDouble(double d)
    {
        Debug.Log("CrimeAI Debug : " + d);
        DebugUIManager.Instance.CrimeDebugString("CrimeAI Debug : " + d);
    }

    public void DebugString(string s)
    {
        Debug.Log("CrimeAI Debug : " + s); // 保持与 PoliceAI 脚本的 DebugString 一致
        DebugUIManager.Instance?.CrimeDebugString("CrimeAI Debug : " + s);
    }

    // =================================================================
    // P/Invoke 声明 (C# 调用 DLL)
    // =================================================================

    [DllImport(DLL_NAME)]
    private static extern void UpdatePerFrame();

    [DllImport(DLL_NAME)]
    private static extern void TransmitInfo(ref CrimeMapInfo mapInfo);

    [DllImport(DLL_NAME)]
    private static extern void SetMoveCallback(CrimeMoveDelegate callback);

    [DllImport(DLL_NAME)]
    private static extern void SetDefraudCallback(CrimeDefraudDelegate callback);

    [DllImport(DLL_NAME)]
    private static extern void SetCloseCombatCallback(CrimeCloseCombatDelegate callback);

    [DllImport(DLL_NAME)]
    private static extern void SetThrustingSlashCallback(CrimeThrustingSlashDelegate callback);

    [DllImport(DLL_NAME)]
    private static extern void SetPlaceMineCallback(CrimePlaceMineDelegate callback);

    [DllImport(DLL_NAME)]
    private static extern void SetPlaceTrapCallback(CrimePlaceTrapDelegate callback);

    [DllImport(DLL_NAME)]
    private static extern void SetThrowMolotovCocktailsCallback(CrimeThrowMolotovCocktailsDelegate callback);

    [DllImport(DLL_NAME)]
    private static extern void SetDebugDoubleCallback(CrimeDebugDoubleDelegate callback);

    [DllImport(DLL_NAME)]
    private static extern void SetDebugStringCallback(CrimeDebugStringDelegate callback);

    // =================================================================
    // Unity 生命周期方法
    // =================================================================

    private void Start()
    {
        // 1. 创建委托实例并保持引用
        moveDelegate = Move;
        defraudDelegate = Defraud;
        closeCombatDelegate = CloseCombat;
        thrustingSlashDelegate = ThrustingSlash;
        placeMineDelegate = PlaceMine;
        placeTrapDelegate = PlaceTrap;
        throwMolotovCocktailsDelegate = ThrowMolotovCocktails;
        debugDoubleDelegate = DebugDouble;
        debugStringDelegate = DebugString;

        // 2. 注册给 C++
        SetMoveCallback(moveDelegate);
        SetDefraudCallback(defraudDelegate);
        SetCloseCombatCallback(closeCombatDelegate);
        SetThrustingSlashCallback(thrustingSlashDelegate);
        SetPlaceMineCallback(placeMineDelegate);
        SetPlaceTrapCallback(placeTrapDelegate);
        SetThrowMolotovCocktailsCallback(throwMolotovCocktailsDelegate);
        SetDebugDoubleCallback(debugDoubleDelegate);
        SetDebugStringCallback(debugStringDelegate);
    }

    private void Update()
    {
        // 每帧更新数据，传输给 DLL，并让 DLL 执行 AI 逻辑
        UpdateMapInfo();
        TransmitInfo(ref mapInfo);
        UpdatePerFrame();
    }

    // =================================================================
    // 数据填充方法
    // =================================================================

    private unsafe void InitialMapInfo()
    {
        mapInfo = new CrimeMapInfo();
    }

    private unsafe void UpdateMapInfo()
    {
        // 如果是空的就初始化一下
        if (mapInfo.Equals(default(CrimeMapInfo)))
            InitialMapInfo();

        // 游戏时间
        mapInfo.gameTime = Time.time;

        // 地图数据 (与 Police 脚本中相同)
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

        // 警察数据 (与 Police 脚本中相同)
        fixed (int* policePtr = mapInfo.police)
        {
            for (int i = 0; i < GameManager.policeAmount; i++)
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

        // 匪徒数据 (注意：这里使用 crimeArray 来填充 crime 数组)
        fixed (int* crimePtr = mapInfo.crime)
        {
            for (int i = 0; i < GameManager.crimeAmount; i++)
            {
                if (i < GameManager.Instance.crimeArray.Length)
                {
                    // 注意：假设您的 GameManager.Instance.crimeArray 存储的是 Crime 对象
                    Crime tempCrime = GameManager.Instance.crimeArray[i];

                    // |x|y|blood|state
                    crimePtr[i] =
                        (int)Math.Pow(10, 8) +
                        tempCrime.GetPosition().x * (int)Math.Pow(10, 6) +
                        tempCrime.GetPosition().y * (int)Math.Pow(10, 4) +
                        tempCrime.blood * (int)Math.Pow(10, 2) +
                        (int)tempCrime.state; // 假设 Crime 对象也有 state 属性
                }
                else
                {
                    crimePtr[i] = 0;
                }
            }
        }

        // NPC 数据 (与 Police 脚本中相同)
        fixed (int* npcPtr = mapInfo.npc)
        {
            for (int i = 0; i < Map.NPCLimit; i++)
            {
                if (i < Map.NPCCount) // 假设 Map.NPCCount 存储了当前 NPC 数量
                {
                    NPC npc = GameManager.Instance.npcArray[i];

                    // |order|x|y|awareness
                    npcPtr[i] = 
                        (int)Math.Pow(10, 8) +
                        (int)npc.npcType * (int)Math.Pow(10, 7) +
                        npc.GetNPCOrder() * (int)Math.Pow(10, 6) +
                        npc.selfPosition.x * (int)Math.Pow(10, 4) +
                        npc.selfPosition.y * (int)Math.Pow(10, 2) +
                        (int)npc.antiFraudAwareness; // 假设 NPC 有 antiFraudAwareness 属性
                }
                else
                {
                    npcPtr[i] = 0;
                }
            }
        }

        // 共有数据
        mapInfo.moveSpeed = Crime.moveSpeed; // 假设 Crime 类中定义了 moveSpeed 等静态属性
        mapInfo.interactSpeed = Crime.interactSpeed;
        mapInfo.thrustingSlashInterval = Crime.thrustingSlashInterval;
        mapInfo.thrustingSlashDistance = Crime.thrustingSlashDistance;
        mapInfo.bloodMax = Crime.bloodMax;
        mapInfo.damage = Crime.damage;
        mapInfo.mineCount = Crime.mineCount;
        mapInfo.trapCount = Crime.trapCount;
        mapInfo.molotovCocktailsCount = Crime.molotovCocktailsCount;
        mapInfo.policeScore = GameManager.policeScore;
        mapInfo.crimeScore = GameManager.crimeScore;
        mapInfo.npcCount = Map.NPCCount;

        // 匪徒的其他独立数据
        fixed (double* crimeThrustingSlashTimePtr = mapInfo.crimeThrustingSlashTime)
        {
            for (int i = 0; i < GameManager.crimeAmount; i++)
            {
                if (i < GameManager.Instance.crimeArray.Length)
                {
                    Crime tempCrime = GameManager.Instance.crimeArray[i];
                    crimeThrustingSlashTimePtr[i] = tempCrime.thrustingSlashTime; // 假设 Crime 对象有 thrustingSlashTime 属性
                }
                else
                {
                    crimeThrustingSlashTimePtr[i] = 0;
                }
            }
        }
    }
}
