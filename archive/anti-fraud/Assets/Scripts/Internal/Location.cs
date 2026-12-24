using System.Collections;
using System.Collections.Generic;
using UnityEngine;

//地块类型
public enum LocationType
{
    Grass,//草
    Road,//道路
    Building,//建筑
    Special,//不能直接走到路上
}

//该位置的类型（生成用）
public enum LocationDetailType
{
    Grass,//草地
    StraightRoad,//直道
    Corner,//拐角
    TJunction,//丁字路口
    CrossRoad,//十字路口
    PoliceOffice,//警察办公室
    FraudFactory,//诈骗园区
}

//该位置的方向
public enum StraightRoadDirection
{
    Vertical,//纵向
    Horizontal,//横向
}

public enum CornerDirection
{
    TopLeft,//上左
    TopRight,//上右
    BottomLeft,//下左
    BottomRight,//下右
}

public enum TJunctionDirection
{
    OpenTop,//上不开
    OpenBottom,//下不开
    OpenLeft,//左不开
    OpenRight,//右不开
}


public class Location : MonoBehaviour
{
    //地块位置
    private Vector3 position;
    //地块细致类型
    private LocationDetailType detailType;
    //地块类型
    public LocationType type;
    //方向
    private int direction;
    //是否有npc
    private bool haveNpc;
    //npc编号
    private int npcOrder;
    //是否有技能书
    private bool haveBook;
    //技能书位置
    private Vector3 bookPositon;
    //是否有武器包
    public bool haveWeaponBag;
    //武器包位置
    private Vector3 weaponBagPositon;
    //是否有墙
    public bool haveWall;
    //墙的血量
    public int wallBlood;
    //是否有地雷
    public bool haveMine;
    //地雷冷却
    public double mineCooldown;
    //地雷伤害
    public int mineDamage;
    //是否有陷阱
    public bool haveTrap;
    //陷阱冷却
    public double trapCooldown;
    //陷阱伤害
    public int trapDamage;
    //陷阱眩晕时间
    public double trapDizzinessTime;
    //是否在燃烧
    public bool isBurning;
    //火焰持续时间
    public double burningTime;

    //模型素材
    public GameObject Grass;
    public GameObject StraightRoad;
    public GameObject Corner;
    public GameObject TJunction;
    public GameObject CrossRoad;
    public GameObject PoliceOffice;
    public GameObject FraudFactory;

    //雷和陷阱
    public GameObject trap_locked;
    public GameObject trap_unlocked;
    public GameObject mine_locked;
    public GameObject mine_unlocked;

    //墙
    public GameObject wallGather;
    public GameObject[] walls = new GameObject[5];

    //技能书模型
    public GameObject Book;
    //武器包模型
    public GameObject WeaponBag;
    //火焰
    public GameObject Fire;

    //初始化
    public void InitialLocation(int x, int y, LocationDetailType ldt, object dir = null)
    {
        position = new Vector3(x, 0, y);
        detailType = ldt;
        direction = dir == null ? 0 : (int)dir;
        type = LocationType.Road;
        haveBook = false;
        haveNpc = false;
        haveWall = false;
        haveTrap = false;
        haveMine = false;

        Grass.gameObject.SetActive(false);
        StraightRoad.gameObject.SetActive(false);
        Corner.gameObject.SetActive(false);
        TJunction.gameObject.SetActive(false);
        CrossRoad.gameObject.SetActive(false);
        PoliceOffice.gameObject.SetActive(false);
        FraudFactory.gameObject.SetActive(false);

        wallGather.SetActive(true);
        foreach(GameObject wall in walls)
        {
            wall.SetActive(false);
        }

        Fire.SetActive(false);

        switch (detailType)
        {
            case LocationDetailType.Grass://如果是草地 直接生成
                Grass.gameObject.SetActive(true);
                type = LocationType.Grass;
                break;

            case LocationDetailType.StraightRoad://如果是直道 判断方向
                StraightRoad.gameObject.SetActive(true);
                if (direction == (int)StraightRoadDirection.Vertical)
                {
                    StraightRoad.transform.Rotate(0, 90, 0);
                    wallGather.transform.Rotate(0, 90, 0);
                }
                    
                break;

            case LocationDetailType.Corner://如果是拐角
                Corner.gameObject.SetActive(true);
                if (direction == (int)CornerDirection.TopLeft)
                    Corner.transform.Rotate(0, 90, 0);
                else if (direction == (int)CornerDirection.TopRight)
                    Corner.transform.Rotate(0, 180, 0);
                else if (direction == (int)CornerDirection.BottomRight)
                    Corner.transform.Rotate(0, -90, 0);
                break;

            case LocationDetailType.TJunction://丁字路口
                TJunction.gameObject.SetActive(true);
                if (direction == (int)TJunctionDirection.OpenBottom)
                    TJunction.transform.Rotate(0, 180, 0);
                else if (direction == (int)TJunctionDirection.OpenRight)
                    TJunction.transform.Rotate(0, 90, 0);
                else if (direction == (int)TJunctionDirection.OpenLeft)
                    TJunction.transform.Rotate(0, -90, 0);
                break;

            case LocationDetailType.CrossRoad://交叉路口直接生成
                CrossRoad.gameObject.SetActive(true);
                break;

            case LocationDetailType.PoliceOffice://警察局
                type = LocationType.Building;
                if (position == new Vector3(0, 0, 0))
                {
                    PoliceOffice.gameObject.SetActive(true);
                }
                if(position == new Vector3(1, 0, 1))
                {
                    type = LocationType.Special;
                }
                    
                break;
            
            case LocationDetailType.FraudFactory://园区
                type = LocationType.Building;
                if (position == new Vector3(Map.row - 2, 0, Map.col - 2))
                { 
                    FraudFactory.gameObject.SetActive(true);
                    type = LocationType.Special;
                }
                break;

        }

        transform.position = position;
        //获取技能书和武器包的位置
        bookPositon = Book.transform.position;
        weaponBagPositon = WeaponBag.transform.position;
    }

    private void Update()
    {
        //灼烧效果
        if(isBurning == true)
        {
            if(Fire.gameObject.activeSelf == false)
                Fire.gameObject.SetActive(true);

            if (burningTime <= 0)
            {
                burningTime = 0;
                isBurning = false;
                Fire.gameObject.SetActive (false);
            }
            else
            {
                burningTime -= Time.deltaTime;
                foreach (Police police in GameManager.Instance.policeArray)
                {
                    if (police.selfPosition == new Vector2Int((int)position.x, (int)position.z))
                        police.burningTime += Time.deltaTime;
                }
                foreach (Crime crime in GameManager.Instance.crimeArray)
                {
                    if (crime.selfPosition == new Vector2Int((int)position.x, (int)position.z))
                        crime.burningTime += Time.deltaTime;
                }

            }
        }
        else
        {
            if (Fire.gameObject.activeSelf == true)
                Fire.gameObject.SetActive(false);
        }
        //地雷
        if(haveMine == true && type == LocationType.Road)
        {
            if(mineCooldown > 0)
            {
                if (mine_locked.gameObject.activeSelf == false)
                    mine_locked.gameObject.SetActive(true);
                if (mine_unlocked.gameObject.activeSelf == true)
                    mine_unlocked.gameObject.SetActive(false);
                mineCooldown -= Time.deltaTime;
            }
            else if(mineCooldown < 0)
            {
                mineCooldown = 0;
            }
            else
            {
                if (mine_locked.gameObject.activeSelf == true)
                    mine_locked.gameObject.SetActive(false);
                if (mine_unlocked.gameObject.activeSelf == false)
                    mine_unlocked.gameObject.SetActive(true);
            }
                
        }

        if(haveMine == false)
        {
            if (mine_locked.gameObject.activeSelf == true)
                mine_locked.gameObject.SetActive(false);
            if (mine_unlocked.gameObject.activeSelf == true)
                mine_unlocked.gameObject.SetActive(false);
        }

        if(haveTrap == true && type == LocationType.Road)
        {
            if (trapCooldown > 0)
            {
                if (trap_locked.gameObject.activeSelf == false)
                    trap_locked.gameObject.SetActive(true);
                if (trap_unlocked.gameObject.activeSelf == true)
                    trap_unlocked.gameObject.SetActive(false);
                trapCooldown -= Time.deltaTime;
            }
            else if (trapCooldown < 0)
            {
                trapCooldown = 0;
            }
            else
            {
                if (trap_locked.gameObject.activeSelf == true)
                    trap_locked.gameObject.SetActive(false);
                if (trap_unlocked.gameObject.activeSelf == false)
                    trap_unlocked.gameObject.SetActive(true);
            }

        }

        if (haveTrap == false)
        {
            if (trap_locked.gameObject.activeSelf == true)
                trap_locked.gameObject.SetActive(false);
            if (trap_unlocked.gameObject.activeSelf == true)
                trap_unlocked.gameObject.SetActive(false);
        }

        //墙
        if (haveWall == true && detailType == LocationDetailType.StraightRoad)
        {
            //墙被拆掉
            if(wallBlood <= 0)
            {
                wallBlood = 0;
                foreach(GameObject wall in walls)
                {
                    wall.SetActive(false);
                }
                haveWall = false;
            }
            //按血量显示不同的模型
            else
            {
                if (walls[wallBlood - 1].activeSelf == false)
                {
                    foreach (GameObject wall in walls)
                    {
                        wall.SetActive(false);
                    }
                    walls[wallBlood - 1].SetActive(true);
                }

                if(haveBook == true)
                    haveBook = false;
            }
        }

        //同步技能书和npc的显示
        if(haveBook == true && type == LocationType.Road)
        {
            if (Book.gameObject.activeSelf == false)
            {
                Book.gameObject.SetActive(true);
            }
            else
            {
                //让书转起来
                Book.transform.rotation = Quaternion.Euler(0f, 120f * Time.time, 0f);

                //上下浮动
                float tempy = Mathf.Sin(Time.time * 2f) * 0.08f;
                Book.transform.position = bookPositon + new Vector3(0, tempy, 0);
            }
        }
        else if (haveBook == false && Book.gameObject.activeSelf == true)
        {
            Book.gameObject.SetActive(false);
        }

        if (haveWeaponBag == true && type == LocationType.Road)
        {
            if (WeaponBag.gameObject.activeSelf == false)
            {
                WeaponBag.gameObject.SetActive(true);
            }
            else
            {
                //让武器包转起来
                WeaponBag.transform.rotation = Quaternion.Euler(0f, 120f * Time.time, 0f);

                //上下浮动
                float tempy = Mathf.Sin(Time.time * 2f) * 0.08f;
                WeaponBag.transform.position = weaponBagPositon + new Vector3(0, tempy, 0);
            }
        }
        else if (haveWeaponBag == false && WeaponBag.gameObject.activeSelf == true)
        {
            WeaponBag.gameObject.SetActive(false);
        }



    }

    //获取位置信息
    public int GetLocationType() => (int)this.type;

    public bool GetBookInfo() => haveBook;

    public bool GetWeaponBagInfo() => haveWeaponBag;
    public bool GetNpcInfo() => haveNpc;
    public bool GetBurningInfo() => isBurning;
    public bool GetWallInfo() => haveWall;

    public int GetWallBlood() => wallBlood;

    public LocationDetailType GetLocationDetailType() => detailType;
    public int GetNpcOrder() => npcOrder;

    public void SetBook(bool b)
    {
        haveBook = b;
    }

    public void SetWeaponBag(bool b)
    {
        haveWeaponBag = b;
    }

    public void SetNpc(bool b)
    {
        haveNpc = b;
    }

    public void SetNpcOrder(int order)
    {
        npcOrder = order;
    }

}
