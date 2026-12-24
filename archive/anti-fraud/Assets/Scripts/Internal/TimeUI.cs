using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class TimeUI : MonoBehaviour
{

    void Update()
    {
        GetComponent<Text>().text = "Game Time : " + Math.Round(Time.time, 2).ToString();
    }
}
