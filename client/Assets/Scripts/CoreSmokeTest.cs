using UnityEngine;
using Chess.Core;
using Chess.Protocol;

/// <summary>
/// Phase 0 smoke test: logs a message coming from Chess.Core to prove the DLL flow works.
/// Attach to any GameObject in a scene, press Play, and check the Console.
/// Remove once Phase 2 starts.
/// </summary>
public class CoreSmokeTest : MonoBehaviour
{
    private void Start()
    {
        Debug.Log(CoreInfo.Hello());
        Debug.Log("Chess.Protocol version: " + ProtocolInfo.Version);
    }
}
