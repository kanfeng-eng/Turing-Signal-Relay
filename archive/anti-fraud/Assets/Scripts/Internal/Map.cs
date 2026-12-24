using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class Map : MonoBehaviour
{
    public static Map Instance;
    private class MapInfo//地图信息
    {
        public LocationDetailType type;//类型
        public object dir;//方向
    }

    public const int row = 16;
    public const int col = 16;

    private const int bookLimit = 8;//书数量上限
    public const double bookUpdateBeginTime = 0;//开始刷新的时间
    public const double bookUpdateInterval = 5;//刷新间隔
    private double bookUpdateTime = -1;//用于计时

    private const int weaponBagLimit = 8;
    public const double weaponBagUpdateBeginTime = 0;
    public const double weaponBagUpdateInterval = 5;
    private double weaponBagUpdateTime = -1;
    

    public static int NPCCount = 0;//npc数量
    public const int NPCLimit = 10;//npc上限
    public const double NPCUpdateBeginTime = 0;//开始刷新的时间
    public const double NPCUpdateInterval = 1;//刷新间隔

    private double NPCUpdateTime = -1;//用于计时

    public GameObject Location;//用于复制出多个位置
    private MapInfo[, ] mapInfo;//用于传输map数据

    public GameObject NPC;//NPC模型

    //获得随机地图
    private void GetRandomMap(int id = 0)
    {
        //地图总数
        const int mapAmount = 8;
        //随机地图号
        int mapID = UnityEngine.Random.Range(1, mapAmount + 1);
        string tempMap = "";

        // ----------------------------------------------测试-------------------------------
        mapID = 0;
        if(id > 0 && id <= mapAmount)
            mapID = id;

        switch (mapID)
        {
            case 0:
                tempMap =
                    "1111111111111111" +
                    "1001001001001001" +
                    "1001001001001001" +
                    "1111111111111111" +
                    "1001001001001001" +
                    "1001001001001001" +
                    "1111111111111111" +
                    "1001001001001001" +
                    "1001001001001001" +
                    "1111111111111111" +
                    "1001001001001001" +
                    "1001001001001001" +
                    "1111111111111111" +
                    "1001001001001001" +
                    "1001001001001001" +
                    "1111111111111111";
                break;

            case 1:
                tempMap =
                    "1111111111111111"+
                    "1000100000100001"+
                    "1000100111100001"+
                    "1111111100111111"+
                    "0000100100100001"+
                    "0000100100100001"+
                    "1111100111111111"+
                    "1000100100101001"+
                    "1000111100101001"+
                    "1111000011101001"+
                    "1001000010001001"+
                    "1001111111111111"+
                    "1001001000001000"+
                    "1001001111111111"+
                    "1001000001000001"+
                    "1111111111111111";
                    break;
            //这是第一个
            //后面的没导入 就按case1 来就行
            //把左上的
            //3 3
            //3 3
            //改成
            //1 1
            //1 0
            //右下就是
            //0 1
            //1 1

            case 2:
                tempMap =
                    "1111111111111111"+
                    "1000000100100001"+
                    "1000000100100001"+
                    "1111111100111111"+
                    "1000100100100001"+
                    "1000100100100001"+
                    "1111100111111111"+
                    "1000100100101001"+
                    "1000111100101001"+
                    "1111000011101001"+
                    "1001011110001001"+
                    "1001110011111111"+
                    "1001010010000000"+
                    "1001011111111111"+
                    "1001000010010001"+
                    "1111111111111111";
                break;
                
            case 3:
                tempMap =
                    "1111111111111111"+
                    "1000000000100001"+
                    "1000000111111001"+
                    "1111111100001111"+
                    "0100100100111001"+
                    "0100100100100001"+
                    "0100100111111111"+
                    "0100100100101001"+
                    "0100111110101101"+
                    "1111100011100101"+
                    "1001000010000101"+
                    "1001111111111111"+
                    "1001010000010001"+
                    "1001011111111111"+
                    "1001000010000001"+
                    "1111111111111111";
                break;
            case 4:
                tempMap =
                    "1111111111111111"+
                    "1000100000100001"+
                    "1011111111111001"+
                    "1110100100001111"+
                    "1000100100111001"+
                    "1000100100100001"+
                    "1111100111111111"+
                    "1000100100101001"+
                    "1000111100101001"+
                    "1111000011101001"+
                    "1001000010001001"+
                    "1001111111111111"+
                    "1001001000000001"+
                    "1001001111111111"+
                    "1001001001010001"+
                    "1111111111011111";
                break;
            case 5:
                tempMap =
                    "1111111111111110"+
                    "1000100000100010"+
                    "1000100111100010"+
                    "1111111100111110"+
                    "0000100100100010"+
                    "0000100100100010"+
                    "1111110111111111"+
                    "1000010100101001"+
                    "1000010100101001"+
                    "1111111111101001"+
                    "1001000010001001"+
                    "1001111111111111"+
                    "1001001000100100"+
                    "1001001111100111"+
                    "1111001000000001"+
                    "0001111111111111";
                break;
            case 6:
                tempMap =
                    "1111111111111110"+
                    "1000000000000010"+
                    "1000000111100010"+
                    "1111111100111110"+
                    "0000100100100010"+
                    "0000100100100010"+
                    "1111100111111111"+
                    "1000100100101001"+
                    "1000100100101001"+
                    "1111111111101001"+
                    "1001000010001001"+
                    "1001111111111111"+
                    "1001001000001001"+
                    "1001001111111001"+
                    "1111000000001001"+
                    "0001111111111111";
                break;
            case 7:
                tempMap =
                    "1111111100011110"+
                    "1000000101110010"+
                    "1000000101000010"+
                    "1111111101111111"+
                    "1000010100100001"+
                    "1001110100100001"+
                    "1111010111111111"+
                    "1000110100101001"+
                    "1100100100101011"+
                    "0111111111101010"+
                    "0101000000001010"+
                    "0101111111111110"+
                    "1101001000001010"+
                    "1001001111111011"+
                    "1111000001001001"+
                    "0001111111111111";
                break;
            case 8:
                tempMap =
                    "1111000000000000"+
                    "1001111111111111"+
                    "1000001000100001"+
                    "1111101001111111"+
                    "1000101001000010"+
                    "1000101101000010"+
                    "1111100111111110"+
                    "1000110100101010"+
                    "1000010100101010"+
                    "1111111111101111"+
                    "1001000000001001"+
                    "1001111000111111"+
                    "1000101111100101"+
                    "1011101000101101"+
                    "1110001111101001"+
                    "0011111000111111";
                break;    
        }

        //创建map数组
        mapInfo = new MapInfo[row, col];
        for (int i = 0; i < row; i++)
            for (int j = 0; j < col; j++)
            {
                mapInfo[i, j] = new MapInfo();                
            }
        //将随机地图在转换成数据
        ReadMap(tempMap);
        
    }

    //将数组信息转化为地块数据
    private void ReadMap(string strMap)
    {

        //新建二维数组
        int[,] map = new int[row, col];

        //将map数据从一维数组转化为二维数组
        for (int i = 0; i < row; i++)
            for (int j = 0; j < col; j++)
            {
                map[i, j] = strMap[i * col + j] - '0';
            }

        for (int i = 0; i < row; i++)
            for (int j = 0; j < col; j++)
            {
                //草地不需要判定方向
                if(map[i, j] == 0)
                {
                    mapInfo[i, j].type = LocationDetailType.Grass;
                    mapInfo[i, j].dir = null;
                }
                //道路有方向需要判定
                else if(map[i, j] == 1)
                {
                    mapInfo[i, j] = GetMapInfo(i, j, map);
                }
            }

        // 左上 2x2 警局区域
        for (int i = 0; i <= 1; i++)
            for (int j = 0; j <= 1; j++)
            {
                mapInfo[i, j].type = LocationDetailType.PoliceOffice;
                mapInfo[i, j].dir = null;
            }

        // 右下 2x2 园区区域
        for (int i = row - 2; i <= row - 1; i++)
            for (int j = col - 2; j <= col - 1; j++)
            {
                mapInfo[i, j].type = LocationDetailType.FraudFactory;
                mapInfo[i, j].dir = null;
            }

    }

    //通过十字范围判断道路类型和方向
    private MapInfo GetMapInfo(int x, int y, int[, ] map)
    {
        MapInfo mapInfo = new MapInfo();

        //检索范围
        Vector2[] range = new Vector2[4]
        {
            new Vector2(1, 0),//up
            new Vector2(0, 1),//left
            new Vector2(-1, 0),//down
            new Vector2(0, -1),//right
            
        };

        //存储周围四个的信息
        string str = "";//上 左 下 右四个字符串
        int sum = 0;//开口数量

        //判断十字范围
        for (int i = 0; i < range.Length; i++)
        {
            int tempx = x + (int)range[i].x;
            int tempy = y + (int)range[i].y;

            //如果地块合法
            if(IsLegal(tempx, tempy) == true && map[tempx, tempy] == 1)
            {
                str += '1';
                sum += 1;
            }
            else
            {
                str += '0';
            }
        }

        //判断类型的方向
        switch(sum)
        {
            case 0:
            case 1:
                mapInfo.type = LocationDetailType.Grass;
                mapInfo.dir = null;
                break;
            case 2:
                if (str == "1100")
                {
                    mapInfo.type = LocationDetailType.Corner;
                    mapInfo.dir = CornerDirection.TopLeft;
                }
                else if (str == "1010")
                {
                    mapInfo.type = LocationDetailType.StraightRoad;
                    mapInfo.dir = StraightRoadDirection.Vertical;
                }
                else if (str == "1001")
                {
                    mapInfo.type = LocationDetailType.Corner;
                    mapInfo.dir = CornerDirection.TopRight;
                }
                else if (str == "0110")
                {
                    mapInfo.type = LocationDetailType.Corner;
                    mapInfo.dir = CornerDirection.BottomLeft;
                }
                else if (str == "0101")
                {
                    mapInfo.type = LocationDetailType.StraightRoad;
                    mapInfo.dir = StraightRoadDirection.Horizontal;
                }
                else
                {
                    mapInfo.type = LocationDetailType.Corner;
                    mapInfo.dir = CornerDirection.BottomRight;
                }
                break;
            case 3:
                if (str[0] == '0')
                {
                    mapInfo.type = LocationDetailType.TJunction;
                    mapInfo.dir = TJunctionDirection.OpenTop;
                }
                else if (str[1] == '0')
                {
                    mapInfo.type = LocationDetailType.TJunction;
                    mapInfo.dir = TJunctionDirection.OpenLeft;
                }
                else if (str[2] == '0')
                {
                    mapInfo.type = LocationDetailType.TJunction;
                    mapInfo.dir = TJunctionDirection.OpenBottom;
                }
                else
                {
                    mapInfo.type = LocationDetailType.TJunction;
                    mapInfo.dir = TJunctionDirection.OpenRight;
                }
                break;
            case 4:
                mapInfo.type = LocationDetailType.CrossRoad;
                mapInfo.dir = null;
                break;
            default:
                break;
        }
        
        return mapInfo;
    }

    //判断是否格子合法
    public static bool IsLegal(double x, double y)
    {
        int tempx = (int)x;
        int tempy = (int)y;

        if(tempx >= 0 && tempy >= 0 && tempx < row && tempy < col)
            return true;
        return false;
    }

    //初始化地图
    private void InitialMap()
    {
        //获取随机地图
        GetRandomMap();

        for(int i = 0; i < row; i++)
            for(int j = 0; j < col; j++)
            {
                //先复制Location出来
                GameObject tempGO = Instantiate(Location, new Vector3(i, 0, j), Quaternion.identity);
                //获取Location类
                GameManager.Instance.map[i, j] = tempGO.GetComponent<Location>();
                //初始化Location
                GameManager.Instance.map[i, j].InitialLocation(i, j, mapInfo[i, j].type, mapInfo[i, j].dir);
                //命名
                tempGO.name = "block( " + i + ", " + j + ")";
                //设置父集合
                tempGO.transform.SetParent(transform);
            }

        Destroy(Location.gameObject);
    }

    private void OnEnable()
    {
        Instance = this;
        InitialMap();
    }

    private void Update()
    {
        //开始刷新技能书
        if (Time.time >= bookUpdateBeginTime)
        {
            //时间超过间隔 生成
            if(bookUpdateTime > bookUpdateInterval || bookUpdateTime < 0)
            {
                SummonBook();
                //时间归零
                bookUpdateTime = 0;
            }
            //累加时间
            bookUpdateTime += Time.deltaTime;
        }

        //开始刷新武器包
        if (Time.time >= weaponBagUpdateBeginTime)
        {
            //时间超过间隔 生成
            if (weaponBagUpdateTime > weaponBagUpdateInterval || weaponBagUpdateTime < 0)
            {
                SummonWeaponBag();
                //时间归零
                weaponBagUpdateTime = 0;
            }
            //累加时间
            weaponBagUpdateTime += Time.deltaTime;
        }

        //开始刷新NPC
        if (Time.time > NPCUpdateBeginTime)
        {
            //与技能书同理
            if (NPCUpdateTime > NPCUpdateInterval || NPCUpdateTime < 0)
            {
                SummonNPC();
                //时间归零
                NPCUpdateTime = 0;
            }

            NPCUpdateTime += Time.deltaTime;
        }

    }

    //随机生成书
    private void SummonBook()
    {
        //统计书的数量 超过上限则不再生成
        int bookCount = 0;
        //存储无书道路数量
        Vector2Int[] library = new Vector2Int[row * col];
        //记数量
        int index = 0;

        for(int i = 0; i< row; i++)
            for (int j = 0;j < col; j++)
            {
                if(GameManager.Instance.map[i, j].GetBookInfo() == true)
                {
                    bookCount += 1;//计数
                }
                //保证不是有墙的道路
                else if (GameManager.Instance.map[i, j].type == LocationType.Road && GameManager.Instance.map[i, j].GetWallInfo() == false && GameManager.Instance.map[i, j].GetWeaponBagInfo() == false)
                {
                    library[index++] = new Vector2Int(i, j);//存储
                }
            }

        //生成一个技能书
        if(bookCount < bookLimit && index != 0)
        {
            Vector2Int tempLoc = library[UnityEngine.Random.Range(0,index)];
            GameManager.Instance.map[tempLoc.x, tempLoc.y].SetBook(true);
        }

    }

    private void SummonWeaponBag()
    {
        //统计书的数量 超过上限则不再生成
        int weaponBagCount = 0;
        //存储无书道路数量
        Vector2Int[] library = new Vector2Int[row * col];
        //记数量
        int index = 0;

        for (int i = 0; i < row; i++)
            for (int j = 0; j < col; j++)
            {
                if (GameManager.Instance.map[i, j].GetWeaponBagInfo() == true)
                {
                    weaponBagCount += 1;//计数
                }
                //保证不是有墙的道路
                else if (GameManager.Instance.map[i, j].type == LocationType.Road && GameManager.Instance.map[i, j].GetWallInfo() == false && GameManager.Instance.map[i, j].GetBookInfo() == false)
                {
                    library[index++] = new Vector2Int(i, j);//存储
                }
            }

        //生成一个技能书
        if (weaponBagCount < weaponBagLimit && index != 0)
        {
            Vector2Int tempLoc = library[UnityEngine.Random.Range(0, index)];
            GameManager.Instance.map[tempLoc.x, tempLoc.y].SetWeaponBag(true);
        }
    }


    //随机生成NPC
    private void SummonNPC()
    {
        Vector2Int[] library = new Vector2Int[row * col];
        int index = 0;

        for(int i = 0; i < row; i++)
            for(int j = 0; j < col; j++)
            {
                //没有NPC且类型为草地
                if (GameManager.Instance.map[i, j].type == LocationType.Grass && GameManager.Instance.map[i, j].GetNpcInfo() == false)
                {
                    library[index++] = new Vector2Int(i, j);//存储
                }
            }

        //生成一个NPC
        if(NPCCount < NPCLimit && index != 0)
        {
            Vector2Int tempLoc = library[UnityEngine.Random.Range(0, index)];
            //设置地块信息
            GameManager.Instance.map[tempLoc.x, tempLoc.y].SetNpc(true);
            GameManager.Instance.map[tempLoc.x, tempLoc.y].SetNpcOrder(NPCCount);
            //生成一个NPC
            GameObject tempGO = Instantiate(NPC, new Vector3(tempLoc.x, 0, tempLoc.y), Quaternion.identity);
            //让NPC出现
            tempGO.gameObject.SetActive(true);
            //设置NPC属性
            var npcInternal = tempGO.GetComponent<NPC>();
            npcInternal.SetAttributes(tempLoc.x, tempLoc.y, NPCCount);
            //加入数组
            GameManager.Instance.npcArray[NPCCount] = npcInternal;

            NPCCount++;
        }
    }
}

