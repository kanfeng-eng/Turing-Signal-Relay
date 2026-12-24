using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class CrimeScoreText : MonoBehaviour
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
            text.text = "Crime Score : " + GameManager.crimeScore.ToString();
        }
    }
}
