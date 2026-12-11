using System;

namespace Common
{
    
    /// <summary>アイテムの種類。増やすときはここに追加</summary>
    public enum ItemType
    {
        Wood,   // 薪
        Meat,   // 肉
        Crystal, // クリスタル
        Coin,   // コイン
    }





    #region SoundManager
    [Serializable]
    public class SoundSettings
    {
        public float masterVolume = 1.0f;
        public float bgmVolume = 0.3f;
        public float seVolume = 0.5f;
    }

    public enum SE
    {
        ChopWood,
        HitDamage,
        Heal,
        Max
    }





    #endregion


}
