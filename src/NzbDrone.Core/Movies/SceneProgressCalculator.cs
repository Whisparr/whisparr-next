namespace NzbDrone.Core.Movies
{
    public static class SceneProgressCalculator
    {
        public static double Calculate(int sceneCount, int monitoredOrFileSceneCount)
        {
            return monitoredOrFileSceneCount > 0 ? sceneCount * 100.0 / monitoredOrFileSceneCount : 100;
        }
    }
}
