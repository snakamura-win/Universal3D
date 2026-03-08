using UnityEngine;

public interface ITarget
{
    Transform transform { get; }
    bool IsDead { get; }
    void SetDamage(int damage);
}