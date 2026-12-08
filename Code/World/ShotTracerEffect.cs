using System;

namespace ZombieDefense;

/// <summary>
/// Short-lived beam visual for player and turret shots. Runs locally on each peer.
/// </summary>
public sealed class ShotTracerEffect : Component
{
	private const float Duration = 0.08f;

	private ModelRenderer _renderer;
	private Color _color;
	private TimeSince _age;

	public static void Spawn( Scene scene, Vector3 start, Vector3 end, Color color )
	{
		if ( !scene.IsValid() ) return;

		var delta = end - start;
		var length = delta.Length;
		if ( length < 2f ) return;

		var go = scene.CreateObject();
		go.Name = "ShotTracer";
		go.WorldPosition = (start + end) * 0.5f;
		go.WorldRotation = Rotation.LookAt( delta.Normal, Vector3.Up );
		go.WorldScale = new Vector3( length / 50f, 0.035f, 0.035f );

		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = Model.Load( "models/dev/box.vmdl" );
		renderer.Tint = color;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;

		var effect = go.AddComponent<ShotTracerEffect>();
		effect._renderer = renderer;
		effect._color = color;
		effect._age = 0f;
	}

	protected override void OnUpdate()
	{
		if ( _age >= Duration )
		{
			GameObject.Destroy();
			return;
		}

		if ( _renderer.IsValid() )
		{
			var alpha = Math.Clamp( 1f - _age / Duration, 0f, 1f );
			_renderer.Tint = _color.WithAlpha( alpha );
		}
	}
}
