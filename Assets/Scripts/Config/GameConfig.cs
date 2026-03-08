
public static class GameConfig
{
    // プレイヤー・ミニオンの所属チーム.
    public enum Team
    {
        Team_InValid = 0,   // NetwrokVarialbeでの無効値としてつかう.
        Team_A = 1,       // 左下チーム.
        Team_B = 2,      // 右上チーム.
    }

    // レーンの種類.
    public enum Lane
    {
        Lane_InValid = 0,
        Lane_Top,
        Lane_Middle,
        Lane_Bottom,
    }

    public static class Utils
    {
        public static GameConfig.Team GetEnemyTeam(GameConfig.Team team)
        {
            if (team == GameConfig.Team.Team_A )
            {
                return GameConfig.Team.Team_B;
            }
            else
            {
                return GameConfig.Team.Team_A;
            }
        }
    }
}