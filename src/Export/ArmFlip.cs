namespace KKPEHeightLock
{
    internal static class ArmFlip
    {
        internal static bool Female(int studioSex, int cardSex) => studioSex == 1 && cardSex == 1;

        // Reject large intentional pose changes. An axial twist can occur with no lateral offset.
        internal static bool Mismatch(float helper, float adjacent, float hand, float axis)
            => helper >= 70f && helper - adjacent >= 55f && helper - hand >= 45f
               && hand <= 55f && axis <= 20f;
    }
}
