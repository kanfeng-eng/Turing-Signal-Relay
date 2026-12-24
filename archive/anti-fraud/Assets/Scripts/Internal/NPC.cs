using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Profiling;

public enum NpcType
{
    elder,//老人：1.2/0.8
    student,//学生：1.2/1.5
    worker,//普通劳动者：0.8/1
    patience,//病人：1.2/1
    whiteCollarWorker,//白领：1/1
}
public class NPC : MonoBehaviour
{
    //交互对象
    public  Crime[] interactCrime;
    public Police[] interactPolice;

    //自身位置
    public Vector2Int selfPosition;
    
    //自身序号
    private int order = 0;

    //父集合
    public GameObject NPCGroup;

    //反诈意识
    public double antiFraudAwareness = 10f;

    //npc类型
    public NpcType npcType;

    //npc方向
    public Direction orientation;
        
    //npc模型
    public GameObject GO_elder;
    public GameObject GO_student;
    public GameObject GO_worker;
    public GameObject GO_leader;
    public GameObject GO_patience;

    //效率影响
    public double defraudedEffective;
    public double educatedEffective;

    //获取NPC定位
    public Vector2Int GetNPCPosition() => selfPosition;

    //获取NPC反诈意识
    public double GetNPCAwareness() => antiFraudAwareness;


    //获取编号
    public int GetNPCOrder() => order;

    //设置属性
    public void SetAttributes(int x, int y, int order)
    {
        //设置位置
        selfPosition.x = x;
        selfPosition.y = y;
        transform.position = new Vector3(selfPosition.x, 1, selfPosition.y);
        //设置编号
        this.order = order;
        //随机npc类型
        for(int i = 0; i < transform.childCount; i++)
        {
            transform.GetChild(i).gameObject.SetActive(false);
        }
        this.npcType = (NpcType)UnityEngine.Random.Range(0, 5);
        switch(npcType)
        {
            case NpcType.elder: 
                defraudedEffective = 1.2;
                educatedEffective = 0.8;
                GO_elder.SetActive(true);
                break;
            case NpcType.student:
                defraudedEffective = 1.2;
                educatedEffective = 1.5;
                GO_student.SetActive(true);
                break;
            case NpcType.worker:
                defraudedEffective = 0.8;
                educatedEffective = 1;
                GO_worker.SetActive(true);
                break;
            case NpcType.patience:
                defraudedEffective = 1.2;
                educatedEffective = 1;
                GO_patience.SetActive(true);
                break;
            case NpcType.whiteCollarWorker:
                defraudedEffective = 1;
                educatedEffective = 1;
                GO_leader.SetActive(true);
                break;
        }

        //设置名字
        transform.name = "NPC ";
        transform.name += order.ToString();
        //设置父集合
        transform.SetParent(NPCGroup.transform);
    }

    private void Start()
    {
        interactCrime = new Crime[3];//后面改成crime.size + police .size
        interactPolice = new Police[3];
        switch ((Direction)UnityEngine.Random.Range(0,4))
        {
            case Direction.up:
                transform.rotation = Quaternion.Euler(0, 90, 0);
                break;
            case Direction.down:
                transform.rotation = Quaternion.Euler(0, -90, 0);
                break;
            case Direction.right:
                transform.rotation = Quaternion.Euler(0, 180, 0);
                break;
            case Direction.left:
                transform.rotation = Quaternion.identity;
                break;
        }
    }

    private void Update()
    {
        //记得加改变朝向
        //GetComponentInChildren<Renderer>().material.color = antiFraudAwareness >= 10 ? new Color(2 - (float)antiFraudAwareness / 10f, 1, 2 - (float)antiFraudAwareness / 10f) : new Color(1, (float)antiFraudAwareness / 10f, (float)antiFraudAwareness / 10f);

        for(int i = 0; i < interactCrime.Length; i++)
        {
            if (interactCrime[i] != null)
            {
                if (Vector2Int.Distance(interactCrime[i].GetPosition(), selfPosition) <= 1)//第一在身边
                {
                    if (interactCrime[i].GetState() == State.Defraud && GameManager.directionVec2[(int)interactCrime[i].orientation] == selfPosition - interactCrime[i].selfPosition)//第二交互对象行为
                    {
                        if (antiFraudAwareness >= 0)//第三有存款
                        {
                            switch (interactCrime[i].orientation)
                            {
                                case Direction.up:
                                    transform.rotation = Quaternion.Euler(0, 90, 0);
                                    break;
                                case Direction.down:
                                    transform.rotation = Quaternion.Euler(0, -90, 0);
                                    break;
                                case Direction.right:
                                    transform.rotation = Quaternion.Euler(0, 180, 0);
                                    break;
                                case Direction.left:
                                    transform.rotation = Quaternion.identity;
                                    break;
                            }
                            //开始诈骗或者反诈
                            antiFraudAwareness += interactCrime[i].GetNormalInteractSpeed() * Time.deltaTime * defraudedEffective;
                            //最小为0 最大为20
                            if (antiFraudAwareness < 0)
                                antiFraudAwareness = 0;

                            //Debug.Log(antiFraudAwareness.ToString());
                            if (antiFraudAwareness != 0)
                                break;
                        }
                    }
                }

                //清空自身状态
                if (interactCrime[i].state == State.Defraud)
                    interactCrime[i].state = State.None;
                interactCrime[i] = null;
            }
        }

        for (int i = 0; i < interactPolice.Length; i++)
        {
            if (interactPolice[i] != null)
            {
                if (Vector2Int.Distance(interactPolice[i].GetPosition(), selfPosition) <= 1)//第一在身边
                {
                    if(interactPolice[i].GetState() == State.AntiFraud && GameManager.directionVec2[(int)interactPolice[i].orientation] == selfPosition - interactPolice[i].selfPosition)
                    {
                        if (antiFraudAwareness <= 20)//第三有存款
                        {
                            switch (interactPolice[i].orientation)
                            {
                                case Direction.up:
                                    transform.rotation = Quaternion.Euler(0, 90, 0);
                                    break;
                                case Direction.down:
                                    transform.rotation = Quaternion.Euler(0, -90, 0);
                                    break;
                                case Direction.right:
                                    transform.rotation = Quaternion.Euler(0, 180, 0);
                                    break;
                                case Direction.left:
                                    transform.rotation = Quaternion.identity;
                                    break;
                            }
                            //开始诈骗或者反诈
                            antiFraudAwareness += interactPolice[i].GetNormalInteractSpeed() * Time.deltaTime * educatedEffective;
                            //最小为0 最大为20
                            if (antiFraudAwareness > 20)
                                antiFraudAwareness = 20;

                            //Debug.Log(antiFraudAwareness.ToString());
                            if (antiFraudAwareness != 20)
                                break;
                        }
                    }
                }

                if(Vector2Int.Distance(interactPolice[i].GetPosition(), selfPosition) <= Police.publicityRange && interactPolice[i].GetState() == State.Publicity)
                {
                    if (antiFraudAwareness <= 20)//第三有存款
                    {
                        //开始诈骗或者反诈
                        antiFraudAwareness += interactPolice[i].GetPublicitySpeed() * Time.deltaTime * educatedEffective;
                        //最小为0 最大为20
                        if (antiFraudAwareness > 20)
                            antiFraudAwareness = 20;

                        //Debug.Log(antiFraudAwareness.ToString());
                        break;
                    }
                }

                //清空自身状态
                if (interactPolice[i].state == State.AntiFraud)
                    interactPolice[i].state = State.None;
                interactPolice[i] = null;
            }
        }

    }
}
