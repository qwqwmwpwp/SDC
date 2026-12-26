using System.Collections.Generic;
using UnityEngine;

// 只管理一个战场、本机视角的表现。请求与实体实例关联，退订或重新进场不会沿用上次加载回调。
internal sealed class ActorVisibility
{
    private readonly LobbyAssets catalog;
    private readonly Transform staging;
    private readonly Dictionary<Player, Pending> loading = new();
    private readonly Dictionary<Player, double> retired = new();

    private sealed class Pending
    {
        internal ResourceRequest Request;
        internal Transform StandIn;
    }

    internal ActorVisibility(LobbyAssets catalog, Transform staging)
    {
        this.catalog = catalog;
        this.staging = staging;
    }

    // 本人一次同步装配，装备 Awake、镜头绑定和个人入场确认都在其后。
    internal void BindLocal(Player actor)
    {
        string key = catalog.Resource(actor.Model);
        var asset = Resources.Load<GameObject>(key);
        if (!asset || !asset.TryGetComponent<ActorModel>(out var source) || !source.Mount)
            throw new System.InvalidOperationException("本人模型或挂点缺失：" + key);
        actor.AttachModel(source, staging);
    }

    internal void Refresh(Player actor, Vector3 observer, float radius)
    {
        float distance = (actor.InteractionPosition - observer).sqrMagnitude;
        if (distance > radius * radius)
        {
            if (actor.ModelRig || loading.ContainsKey(actor))
            {
                Forget(actor);
                actor.DetachModel();
                retired[actor] = Time.unscaledTimeAsDouble;
            }
            return;
        }
        // 外沿立即释放，刚刚退出后留 2 米的防抖带。停在带内也会很快显示，不影响可交火距离。
        if (retired.TryGetValue(actor, out double left))
        {
            if (distance > (radius - 2f) * (radius - 2f) && Time.unscaledTimeAsDouble - left < .3) return;
            retired.Remove(actor);
        }
        if (actor.ModelRig) actor.ModelRig.SetDetail(distance);
        if (!loading.TryGetValue(actor, out var pending))
        {
            if (actor.ModelRig) return;
            pending = new Pending
            {
                Request = Resources.LoadAsync<GameObject>(catalog.Resource(actor.Model)),
                StandIn = CreateStandIn(actor)
            };
            loading.Add(actor, pending);
        }
        // 模型与替代体都取射手实际看到的位置。首帧动画提交后才交付真实受击区。
        if (actor.ModelRig && actor.ModelReady)
        {
            actor.ModelRig.Show(true);
            Forget(actor);
            return;
        }
        PlaceStandIn(actor, pending.StandIn);
        if (!actor.isActiveAndEnabled || pending.Request == null || !pending.Request.isDone) return;

        var root = pending.Request.asset as GameObject;
        pending.Request = null;
        if (!root || !root.TryGetComponent<ActorModel>(out var source))
        {
            Debug.LogError("角色资源缺少战斗模型，保留简化外形：" + catalog.Resource(actor.Model), actor);
            return;
        }
        actor.AttachModel(source, staging);
        actor.ModelRig.SetDetail(distance);
        if (actor.IsDead) Forget(actor);
        else actor.ModelRig.Show(false);
    }

    internal void Forget(Player actor)
    {
        retired.Remove(actor);
        if (!loading.Remove(actor, out var pending) || !pending.StandIn) return;
        pending.StandIn.gameObject.SetActive(false);
        Object.Destroy(pending.StandIn.gameObject);
    }

    // 跟随本机实际显示的根位姿。死亡后行为已清空倒地方向，改读和正式尸体相同的致死记录。
    private static void PlaceStandIn(Player actor, Transform root)
    {
        var progress = actor.IsDead
            ? new BodyProgress(BodyStage.Grounded, actor.GetComponent<CharacterHealth>().DeathDirection.z > 0f, 0, 1f, 1f)
            : actor.BodyProgress;
        var body = new CombatBody(Vector3.zero, 0f, progress, actor.GaitSettings);
        if (actor.DisplayPose is Pose pose)
            root.SetPositionAndRotation(pose.position + pose.rotation * body.Pivot, pose.rotation * body.Rotation);
        else root.SetLocalPositionAndRotation(body.Pivot, body.Rotation);
        for (int i = 0; i < CombatBody.Regions.Length; ++i)
            root.GetChild(i).localPosition = body.Zone(CombatBody.Regions[i]).center - Vector3.up * CombatBody.Waist;
    }

    // 完整模型尚在读取时，轮廓和受击区同时就绪。外形从属于本机副本，不参与主机逻辑复核。
    private Transform CreateStandIn(Player actor)
    {
        var root = new GameObject("载入中的角色").transform;
        root.SetParent(actor.transform, false);
        var health = actor.GetComponent<CharacterHealth>();
        int layer = LayerMask.NameToLayer("CharacterHurtbox");
        foreach (var region in CombatBody.Regions)
        {
            Bounds zone = CombatBody.Shape(region);
            var part = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            part.transform.SetParent(root, false);
            part.transform.localScale = new Vector3(zone.size.x, zone.size.y * .5f, zone.size.z);
            part.layer = layer;
            part.GetComponent<CapsuleCollider>().isTrigger = true;
            part.GetComponent<MeshRenderer>().sharedMaterial = catalog.StandInMaterial;
            part.AddComponent<CharacterHurtbox>().Bind(health, region);
        }
        return root;
    }
}
