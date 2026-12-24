using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

//主函数
public class GameManager : MonoBehaviour
{
    //指向自身的指针
    public static GameManager Instance;

    //用于存放地图数据的二维数组
    public Location[, ] map;


    //用于初始化Map的
    public GameObject GO_Map;

    //角色模型
    public GameObject GO_Crime;
    public GameObject GO_Police;

    public const int policeAmount = 3;
    public const int crimeAmount = 3;

    //npc数组
    public NPC[] npcArray;

    //crime数组
    public Crime[] crimeArray;

    //police数组
    public Police[] policeArray;

    public static int policeScore = 0;
    public static int crimeScore = 0;

    //方向
    public static readonly Vector2Int[] directionVec2 = new Vector2Int[4]{new Vector2Int(-1, 0), new Vector2Int(1, 0), new Vector2Int(0, -1), new Vector2Int(0, 1)};
    public static readonly Vector3[] directionVec3 = new Vector3[4] { new Vector3(-1, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 0, -1), new Vector3(0, 0, 1) };

    private void Awake()
    {
        //设置帧率
        Application.targetFrameRate = 60;

        //初始化指针
        Instance = this;

        //初始化地图设置
        map = new Location[Map.row, Map.col];
        GO_Map.gameObject.SetActive(true);

        //初始化数组
        npcArray = new NPC[Map.NPCLimit];

        //初始化角色数组
        policeArray = new Police[3];
        crimeArray = new Crime[3];

        //生成角色
        GO_Crime.gameObject.SetActive(false);
        GO_Police.gameObject.SetActive(false);
        for (int i = 0; i < 3; i++)
        {
            GameObject gc = Instantiate(GO_Crime);
            gc.GetComponent<Human>().SetAttributes(15 - i % 2, 15 - i / 2, i);
            crimeArray[i] = gc.GetComponent<Crime>();
            gc.SetActive(true);
            GameObject gp = Instantiate(GO_Police);
            gp.GetComponent<Police>().SetAttributes(i % 2, i / 2, i);
            policeArray[i] = gp.GetComponent<Police>();
            gp.SetActive(true);
        }

        
        

    }

    // Update is called once per frame
    void Update()
    {
        //分数计算
        double tempPoliceScore = 0;
        double tempCrimeScore = 0;
        foreach (NPC npc in GameManager.Instance.npcArray)
        {
            if (npc == null) continue;
            else if (npc.antiFraudAwareness >= 10)
                tempPoliceScore += npc.antiFraudAwareness - 10;
            else
                tempCrimeScore += 10 - npc.antiFraudAwareness;
        }
        policeScore = (int)tempPoliceScore;
        crimeScore = (int)tempCrimeScore;


        if (Time.time >= 10 * 60)
            Time.timeScale = 0f;
    }

}
