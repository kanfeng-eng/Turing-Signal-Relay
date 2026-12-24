using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class PoliceScoreText : MonoBehaviour
{
    Text text;
    private void Start()
    {
        text = GetComponent<Text>();
    }
    private void Update()
    {
        if (text != null)
        {
            text.text = "Police Score : " + GameManager.policeScore.ToString();
        }
    }
}
