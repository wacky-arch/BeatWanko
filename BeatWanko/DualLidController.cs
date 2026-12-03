using System;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using VRUIControls;

namespace BeatWanko;

internal sealed class DualLidController : MonoBehaviour
{
	internal const float GuardDurationSeconds = 0.5f;

	internal const float HoldDurationSeconds = 0.5f;

	internal const float TriggerThreshold = 0.5f;

	internal const float MaxStepDeltaSeconds = 0.05f;

	private const float HitPaddingUnits = 0.8f;

	private const float AuxLaserFallbackLength = 3.2f;

	private const string DefaultHintText = "左手で「🍜 お椀」・右手で「🥢 蓋」を同時トリガー 0.5秒長押しで終了";

	private static readonly FieldInfo LeftControllerField = typeof(VRPointer).GetField("_leftVRController", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

	private static readonly FieldInfo RightControllerField = typeof(VRPointer).GetField("_rightVRController", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

	private static readonly FieldInfo LaserPointerField = typeof(VRPointer).GetField("_laserPointer", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

	private static readonly Color ColorIdle = Color.white;

	private static readonly Color ColorGuard = new Color(0.565f, 0.643f, 0.682f, 1f);

	private static readonly Color ColorLeftAim = new Color(1f, 0.835f, 0.310f, 1f);

	private static readonly Color ColorRightAim = new Color(0.502f, 0.847f, 1f, 1f);

	private static readonly Color ColorReady = new Color(0.412f, 0.941f, 0.682f, 1f);

	private static readonly Color ColorHintDefault = new Color(0.690f, 0.745f, 0.773f, 1f);

	private struct SlotVisual
	{
		public Button Button;

		public RectTransform Rect;

		public CanvasGroup CanvasGroup;

		public TextMeshProUGUI Label;

		public Image Background;

		public Color BaseBgColor;
	}

	private readonly System.Random _rng = new System.Random();

	private SlotVisual[] _leftSlots = new SlotVisual[3];

	private SlotVisual[] _rightSlots = new SlotVisual[3];

	private TextMeshProUGUI _hintText;

	private RectTransform _panelRect;

	private Image _leftReticle;

	private Image _rightReticle;

	private LineRenderer _auxLaser;

	private bool _auxLaserMaterialTried;

	private VRPointer _cachedPointer;

	private int _activeLeftSlot = -1;

	private int _activeRightSlot = -1;

	private float _guardRemaining;

	private float _holdElapsed;

	private bool _closeTriggered;

	private bool _initialized;

	internal bool IsHolding { get; private set; }

	internal static void PickNextSlots(System.Random rng, int prevLeft, int prevRight, out int leftSlot, out int rightSlot)
	{
		if (rng == null)
		{
			rng = new System.Random();
		}
		if (prevLeft >= 0 && prevLeft < 3 && prevRight >= 0 && prevRight < 3)
		{
			int prevCombined = prevLeft * 3 + prevRight;
			int pick = rng.Next(0, 8);
			if (pick >= prevCombined)
			{
				pick++;
			}
			leftSlot = pick / 3;
			rightSlot = pick % 3;
			return;
		}
		leftSlot = rng.Next(0, 3);
		rightSlot = rng.Next(0, 3);
	}

	internal static bool EvaluateStep(ref float guardRemaining, ref float holdElapsed, ref bool closeTriggered, bool canTickGuard, bool leftReady, bool rightReady, float rawDeltaTime, out bool justClosed)
	{
		justClosed = false;
		float dt = ((rawDeltaTime > 0f) ? Math.Min(rawDeltaTime, MaxStepDeltaSeconds) : 0f);
		if (closeTriggered)
		{
			return false;
		}
		if (guardRemaining > 0f)
		{
			if (canTickGuard)
			{
				guardRemaining = Math.Max(0f, guardRemaining - dt);
			}
			holdElapsed = 0f;
			return false;
		}
		if (leftReady && rightReady)
		{
			holdElapsed += dt;
			if (holdElapsed >= HoldDurationSeconds)
			{
				holdElapsed = HoldDurationSeconds;
				closeTriggered = true;
				justClosed = true;
			}
			return true;
		}
		holdElapsed = 0f;
		return false;
	}

	internal void Initialize(PanelHost host, RectTransform panelRect)
	{
		if (host == null)
		{
			return;
		}
		_panelRect = panelRect;
		_hintText = host.LidHintText;
		_leftSlots[0] = BuildSlotVisual(host.BowlSlot0);
		_leftSlots[1] = BuildSlotVisual(host.BowlSlot1);
		_leftSlots[2] = BuildSlotVisual(host.BowlSlot2);
		_rightSlots[0] = BuildSlotVisual(host.LidSlot0);
		_rightSlots[1] = BuildSlotVisual(host.LidSlot1);
		_rightSlots[2] = BuildSlotVisual(host.LidSlot2);
		CreateReticles();
		CreateAuxLaser();
		_initialized = true;
		BeginPanelSession();
	}

	internal void BeginPanelSession()
	{
		_guardRemaining = GuardDurationSeconds;
		_holdElapsed = 0f;
		_closeTriggered = false;
		IsHolding = false;
		PickNextSlots(_rng, _activeLeftSlot, _activeRightSlot, out _activeLeftSlot, out _activeRightSlot);
		ApplySlotVisibility();
		HideReticles();
		DisableAuxLaser();
		UpdateVisuals(leftAimed: false, leftTrigger: false, rightAimed: false, rightTrigger: false, isHolding: false, justClosed: false);
	}

	private void OnDisable()
	{
		_holdElapsed = 0f;
		IsHolding = false;
		HideReticles();
		DisableAuxLaser();
	}

	private void OnDestroy()
	{
		_holdElapsed = 0f;
		IsHolding = false;
		DestroyVisualHelpers();
	}

	private void Update()
	{
		if (!_initialized)
		{
			return;
		}
		VRPointer vrPointer = ResolveActivePointer();
		VRController leftCtrl = null;
		VRController rightCtrl = null;
		if (vrPointer != null)
		{
			TryEnsureAuxLaserMaterial(vrPointer);
			leftCtrl = LeftControllerField?.GetValue(vrPointer) as VRController;
			rightCtrl = RightControllerField?.GetValue(vrPointer) as VRController;
		}
		bool hasLeftRay = TryGetControllerRay(leftCtrl, out Vector3 leftOrigin, out Vector3 leftDir);
		bool hasRightRay = TryGetControllerRay(rightCtrl, out Vector3 rightOrigin, out Vector3 rightDir);

		UpdatePanelReticle(_leftReticle, hasLeftRay, leftOrigin, leftDir, out bool hasLeftPanelHit, out Vector3 leftPanelHit);
		UpdatePanelReticle(_rightReticle, hasRightRay, rightOrigin, rightDir, out bool hasRightPanelHit, out Vector3 rightPanelHit);
		UpdateAuxLaser(vrPointer, leftCtrl, rightCtrl, hasLeftRay, leftOrigin, leftDir, hasLeftPanelHit, leftPanelHit, hasRightRay, rightOrigin, rightDir, hasRightPanelHit, rightPanelHit);

		RectTransform activeLeftRect = ((_activeLeftSlot >= 0 && _activeLeftSlot < _leftSlots.Length) ? _leftSlots[_activeLeftSlot].Rect : null);
		RectTransform activeRightRect = ((_activeRightSlot >= 0 && _activeRightSlot < _rightSlots.Length) ? _rightSlots[_activeRightSlot].Rect : null);
		bool leftAimed = hasLeftRay && activeLeftRect != null && RayHitsRectTransform(leftOrigin, leftDir, activeLeftRect, HitPaddingUnits);
		bool rightAimed = hasRightRay && activeRightRect != null && RayHitsRectTransform(rightOrigin, rightDir, activeRightRect, HitPaddingUnits);

		bool leftTrigger = leftCtrl != null && leftCtrl.active && leftCtrl.triggerValue >= TriggerThreshold;
		bool rightTrigger = rightCtrl != null && rightCtrl.active && rightCtrl.triggerValue >= TriggerThreshold;

		bool canTickGuard = !string.Equals(SceneManager.GetActiveScene().name, "GameCore", StringComparison.Ordinal)
			&& !Session.IsSceneInTransitionPublic
			&& vrPointer != null;

		bool isHolding = EvaluateStep(
			ref _guardRemaining,
			ref _holdElapsed,
			ref _closeTriggered,
			canTickGuard,
			leftAimed && leftTrigger,
			rightAimed && rightTrigger,
			Time.unscaledDeltaTime,
			out bool justClosed);

		IsHolding = isHolding;
		UpdateVisuals(leftAimed, leftTrigger, rightAimed, rightTrigger, isHolding, justClosed);

		if (justClosed)
		{
			HideReticles();
			DisableAuxLaser();
			Session.RequestCloseLid();
		}
	}

	private static SlotVisual BuildSlotVisual(Button button)
	{
		SlotVisual visual = default(SlotVisual);
		if (button == null)
		{
			return visual;
		}
		visual.Button = button;
		visual.Rect = button.GetComponent<RectTransform>();
		button.transition = Selectable.Transition.None;
		CanvasGroup cg = button.GetComponent<CanvasGroup>();
		if (cg == null)
		{
			cg = button.gameObject.AddComponent<CanvasGroup>();
		}
		visual.CanvasGroup = cg;
		visual.Label = button.GetComponentInChildren<TextMeshProUGUI>(includeInactive: true);
		Image[] images = button.GetComponentsInChildren<Image>(includeInactive: true);
		Image bg = null;
		for (int i = 0; i < images.Length; i++)
		{
			if (images[i] != null && string.Equals(images[i].name, "BG", StringComparison.OrdinalIgnoreCase))
			{
				bg = images[i];
				break;
			}
		}
		if (bg == null && images.Length > 0)
		{
			bg = images[0];
		}
		visual.Background = bg;
		visual.BaseBgColor = ((bg != null) ? bg.color : Color.white);
		return visual;
	}

	private void ApplySlotVisibility()
	{
		for (int i = 0; i < _leftSlots.Length; i++)
		{
			SetSlotVisible(_leftSlots[i], i == _activeLeftSlot);
		}
		for (int i = 0; i < _rightSlots.Length; i++)
		{
			SetSlotVisible(_rightSlots[i], i == _activeRightSlot);
		}
	}

	private static void SetSlotVisible(SlotVisual slot, bool visible)
	{
		if (slot.CanvasGroup == null)
		{
			return;
		}
		slot.CanvasGroup.alpha = (visible ? 1f : 0f);
		slot.CanvasGroup.interactable = visible;
		slot.CanvasGroup.blocksRaycasts = visible;
	}

	private void UpdateVisuals(bool leftAimed, bool leftTrigger, bool rightAimed, bool rightTrigger, bool isHolding, bool justClosed)
	{
		bool inGuard = _guardRemaining > 0f && !_closeTriggered;
		UpdateLeftButtonVisual(inGuard, leftAimed, leftTrigger);
		UpdateRightButtonVisual(inGuard, rightAimed, rightTrigger);
		UpdateHintVisual(inGuard, isHolding, justClosed);
	}

	private void UpdateLeftButtonVisual(bool inGuard, bool aimed, bool trigger)
	{
		if (_activeLeftSlot < 0 || _activeLeftSlot >= _leftSlots.Length)
		{
			return;
		}
		SlotVisual slot = _leftSlots[_activeLeftSlot];
		if (slot.Label != null)
		{
			if (inGuard)
			{
				slot.Label.text = "🍜 お椀（左手）";
				slot.Label.color = ColorGuard;
			}
			else if (aimed && trigger)
			{
				slot.Label.text = "🍜 お椀 OK!";
				slot.Label.color = ColorReady;
			}
			else if (aimed)
			{
				slot.Label.text = "🍜 お椀（トリガーを引く）";
				slot.Label.color = ColorLeftAim;
			}
			else
			{
				slot.Label.text = "🍜 お椀（左手）";
				slot.Label.color = ColorIdle;
			}
		}
		if (slot.Background != null)
		{
			if (inGuard)
			{
				slot.Background.color = Color.Lerp(slot.BaseBgColor, ColorGuard, 0.35f);
			}
			else if (aimed && trigger)
			{
				slot.Background.color = Color.Lerp(slot.BaseBgColor, ColorReady, 0.45f);
			}
			else if (aimed)
			{
				slot.Background.color = Color.Lerp(slot.BaseBgColor, ColorLeftAim, 0.35f);
			}
			else
			{
				slot.Background.color = slot.BaseBgColor;
			}
		}
	}

	private void UpdateRightButtonVisual(bool inGuard, bool aimed, bool trigger)
	{
		if (_activeRightSlot < 0 || _activeRightSlot >= _rightSlots.Length)
		{
			return;
		}
		SlotVisual slot = _rightSlots[_activeRightSlot];
		if (slot.Label != null)
		{
			if (inGuard)
			{
				slot.Label.text = "🥢 蓋（右手）";
				slot.Label.color = ColorGuard;
			}
			else if (aimed && trigger)
			{
				slot.Label.text = "🥢 蓋 OK!";
				slot.Label.color = ColorReady;
			}
			else if (aimed)
			{
				slot.Label.text = "🥢 蓋（トリガーを引く）";
				slot.Label.color = ColorRightAim;
			}
			else
			{
				slot.Label.text = "🥢 蓋（右手）";
				slot.Label.color = ColorIdle;
			}
		}
		if (slot.Background != null)
		{
			if (inGuard)
			{
				slot.Background.color = Color.Lerp(slot.BaseBgColor, ColorGuard, 0.35f);
			}
			else if (aimed && trigger)
			{
				slot.Background.color = Color.Lerp(slot.BaseBgColor, ColorReady, 0.45f);
			}
			else if (aimed)
			{
				slot.Background.color = Color.Lerp(slot.BaseBgColor, ColorRightAim, 0.35f);
			}
			else
			{
				slot.Background.color = slot.BaseBgColor;
			}
		}
	}

	private void UpdateHintVisual(bool inGuard, bool isHolding, bool justClosed)
	{
		if (_hintText == null)
		{
			return;
		}
		if (justClosed || _closeTriggered)
		{
			_hintText.text = "🍜 ごちそうさまでした！蓋を閉じました";
			_hintText.color = ColorReady;
			return;
		}
		if (inGuard)
		{
			_hintText.text = $"誤操作防止ガード中… ({_guardRemaining:0.0}秒)";
			_hintText.color = ColorGuard;
			return;
		}
		if (isHolding)
		{
			int pct = Mathf.Clamp(Mathf.RoundToInt((_holdElapsed / HoldDurationSeconds) * 100f), 0, 100);
			int filled = Mathf.Clamp(Mathf.RoundToInt((_holdElapsed / HoldDurationSeconds) * 8f), 0, 8);
			string bar = new string('█', filled) + new string('░', 8 - filled);
			_hintText.text = $"🍜 蓋を閉じています… [{bar}] {pct}%（次の曲を一時停止中）";
			_hintText.color = ColorReady;
			return;
		}
		_hintText.text = DefaultHintText;
		_hintText.color = ColorHintDefault;
	}

	private void CreateReticles()
	{
		if (_panelRect == null)
		{
			return;
		}
		_leftReticle = CreateSingleReticle("BeatWankoLeftReticle", ColorLeftAim);
		_rightReticle = CreateSingleReticle("BeatWankoRightReticle", ColorRightAim);
	}

	private Image CreateSingleReticle(string name, Color color)
	{
		GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
		RectTransform rt = go.GetComponent<RectTransform>();
		rt.SetParent(_panelRect, worldPositionStays: false);
		rt.sizeDelta = new Vector2(2.4f, 2.4f);
		rt.localRotation = Quaternion.Euler(0f, 0f, 45f);
		rt.SetAsLastSibling();
		Image img = go.GetComponent<Image>();
		img.color = new Color(color.r, color.g, color.b, 0.9f);
		img.raycastTarget = false;
		go.SetActive(value: false);
		return img;
	}

	private void HideReticles()
	{
		if (_leftReticle != null && _leftReticle.gameObject.activeSelf)
		{
			_leftReticle.gameObject.SetActive(value: false);
		}
		if (_rightReticle != null && _rightReticle.gameObject.activeSelf)
		{
			_rightReticle.gameObject.SetActive(value: false);
		}
	}

	private void CreateAuxLaser()
	{
		try
		{
			GameObject go = new GameObject("BeatWankoAuxLaser");
			go.transform.SetParent(transform, worldPositionStays: false);
			_auxLaser = go.AddComponent<LineRenderer>();
			_auxLaser.useWorldSpace = true;
			_auxLaser.positionCount = 2;
			_auxLaser.startWidth = 0.0045f;
			_auxLaser.endWidth = 0.002f;
			_auxLaser.numCapVertices = 2;
			_auxLaser.enabled = false;
			_auxLaserMaterialTried = false;
		}
		catch (Exception ex)
		{
			Plugin.Log?.Warn("[BeatWanko] CreateAuxLaser failed: " + ex.Message);
			_auxLaser = null;
		}
	}

	private void TryEnsureAuxLaserMaterial(VRPointer vrPointer)
	{
		if (_auxLaser == null || _auxLaserMaterialTried)
		{
			return;
		}
		_auxLaserMaterialTried = true;
		try
		{
			Material mat = null;
			if (vrPointer != null && LaserPointerField != null)
			{
				VRLaserPointer lp = LaserPointerField.GetValue(vrPointer) as VRLaserPointer;
				if (lp != null)
				{
					MeshRenderer mr = lp.GetComponentInChildren<MeshRenderer>(includeInactive: true);
					if (mr != null && mr.sharedMaterial != null)
					{
						mat = new Material(mr.sharedMaterial);
					}
				}
			}
			if (mat == null)
			{
				Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default") ?? Shader.Find("Unlit/Color");
				if (shader != null)
				{
					mat = new Material(shader);
				}
			}
			if (mat != null)
			{
				_auxLaser.sharedMaterial = mat;
			}
			else
			{
				UnityEngine.Object.Destroy(_auxLaser.gameObject);
				_auxLaser = null;
			}
		}
		catch
		{
			try
			{
				if (_auxLaser != null)
				{
					UnityEngine.Object.Destroy(_auxLaser.gameObject);
				}
			}
			catch
			{
			}
			_auxLaser = null;
		}
	}

	private void DisableAuxLaser()
	{
		if (_auxLaser != null && _auxLaser.enabled)
		{
			_auxLaser.enabled = false;
		}
	}

	private void DestroyVisualHelpers()
	{
		try
		{
			if (_leftReticle != null)
			{
				UnityEngine.Object.Destroy(_leftReticle.gameObject);
			}
		}
		catch
		{
		}
		try
		{
			if (_rightReticle != null)
			{
				UnityEngine.Object.Destroy(_rightReticle.gameObject);
			}
		}
		catch
		{
		}
		try
		{
			if (_auxLaser != null)
			{
				UnityEngine.Object.Destroy(_auxLaser.gameObject);
			}
		}
		catch
		{
		}
		_leftReticle = null;
		_rightReticle = null;
		_auxLaser = null;
	}

	private VRPointer ResolveActivePointer()
	{
		if (_cachedPointer != null && _cachedPointer.isActiveAndEnabled && _cachedPointer.gameObject.activeInHierarchy)
		{
			return _cachedPointer;
		}
		_cachedPointer = null;
		VRPointer[] activePointers = UnityEngine.Object.FindObjectsOfType<VRPointer>();
		for (int i = 0; i < activePointers.Length; i++)
		{
			VRPointer p = activePointers[i];
			if (p != null && p.isActiveAndEnabled && p.gameObject.activeInHierarchy)
			{
				_cachedPointer = p;
				return _cachedPointer;
			}
		}
		VRPointer[] allPointers = Resources.FindObjectsOfTypeAll<VRPointer>();
		for (int i = 0; i < allPointers.Length; i++)
		{
			VRPointer p = allPointers[i];
			if (p != null && p.isActiveAndEnabled && p.gameObject.activeInHierarchy)
			{
				_cachedPointer = p;
				return _cachedPointer;
			}
		}
		return null;
	}

	private static bool TryGetControllerRay(VRController ctrl, out Vector3 origin, out Vector3 dir)
	{
		if (ctrl == null || !ctrl.active)
		{
			origin = Vector3.zero;
			dir = Vector3.forward;
			return false;
		}
		Transform anchor = ((ctrl.viewAnchorTransform != null) ? ctrl.viewAnchorTransform : ctrl.transform);
		if (anchor == null)
		{
			origin = Vector3.zero;
			dir = Vector3.forward;
			return false;
		}
		origin = anchor.position;
		dir = anchor.forward;
		if (dir.sqrMagnitude < 0.0001f)
		{
			return false;
		}
		dir.Normalize();
		return true;
	}

	private void UpdatePanelReticle(Image reticle, bool hasRay, Vector3 origin, Vector3 dir, out bool onPanel, out Vector3 hitWorld)
	{
		onPanel = false;
		hitWorld = Vector3.zero;
		if (reticle == null)
		{
			return;
		}
		if (!hasRay || _panelRect == null)
		{
			if (reticle.gameObject.activeSelf)
			{
				reticle.gameObject.SetActive(value: false);
			}
			return;
		}
		if (TryRaycastRect(_panelRect, origin, dir, 0f, out hitWorld, out Vector2 localPoint))
		{
			onPanel = true;
			reticle.rectTransform.anchoredPosition = localPoint;
			if (!reticle.gameObject.activeSelf)
			{
				reticle.gameObject.SetActive(value: true);
			}
			reticle.rectTransform.SetAsLastSibling();
			return;
		}
		if (reticle.gameObject.activeSelf)
		{
			reticle.gameObject.SetActive(value: false);
		}
	}

	private void UpdateAuxLaser(
		VRPointer vrPointer,
		VRController leftCtrl,
		VRController rightCtrl,
		bool hasLeftRay,
		Vector3 leftOrigin,
		Vector3 leftDir,
		bool hasLeftPanelHit,
		Vector3 leftPanelHit,
		bool hasRightRay,
		Vector3 rightOrigin,
		Vector3 rightDir,
		bool hasRightPanelHit,
		Vector3 rightPanelHit)
	{
		if (_auxLaser == null || vrPointer == null)
		{
			return;
		}
		VRController lastSelected = null;
		try
		{
			lastSelected = vrPointer.lastSelectedVrController;
		}
		catch
		{
		}
		bool showLeft = false;
		bool showRight = false;
		if (lastSelected == rightCtrl)
		{
			showLeft = hasLeftRay;
		}
		else if (lastSelected == leftCtrl)
		{
			showRight = hasRightRay;
		}
		else if (hasLeftRay)
		{
			showLeft = true;
		}

		if (showLeft)
		{
			Vector3 end = (hasLeftPanelHit ? leftPanelHit : (leftOrigin + leftDir * AuxLaserFallbackLength));
			_auxLaser.startColor = ColorLeftAim;
			_auxLaser.endColor = new Color(ColorLeftAim.r, ColorLeftAim.g, ColorLeftAim.b, 0.25f);
			_auxLaser.SetPosition(0, leftOrigin);
			_auxLaser.SetPosition(1, end);
			if (!_auxLaser.enabled)
			{
				_auxLaser.enabled = true;
			}
		}
		else if (showRight)
		{
			Vector3 end = (hasRightPanelHit ? rightPanelHit : (rightOrigin + rightDir * AuxLaserFallbackLength));
			_auxLaser.startColor = ColorRightAim;
			_auxLaser.endColor = new Color(ColorRightAim.r, ColorRightAim.g, ColorRightAim.b, 0.25f);
			_auxLaser.SetPosition(0, rightOrigin);
			_auxLaser.SetPosition(1, end);
			if (!_auxLaser.enabled)
			{
				_auxLaser.enabled = true;
			}
		}
		else
		{
			DisableAuxLaser();
		}
	}

	private static bool RayHitsRectTransform(Vector3 origin, Vector3 dir, RectTransform rectTransform, float padding)
	{
		return TryRaycastRect(rectTransform, origin, dir, padding, out _, out _);
	}

	private static bool TryRaycastRect(RectTransform rectTransform, Vector3 origin, Vector3 dir, float padding, out Vector3 worldHit, out Vector2 localPoint)
	{
		worldHit = Vector3.zero;
		localPoint = Vector2.zero;
		if (rectTransform == null || !rectTransform.gameObject.activeInHierarchy)
		{
			return false;
		}
		Plane plane = new Plane(rectTransform.forward, rectTransform.position);
		Ray ray = new Ray(origin, dir);
		if (!plane.Raycast(ray, out float enter) || enter <= 0f || enter > 15f)
		{
			return false;
		}
		worldHit = ray.GetPoint(enter);
		Vector3 local3D = rectTransform.InverseTransformPoint(worldHit);
		localPoint = new Vector2(local3D.x, local3D.y);
		Rect rect = rectTransform.rect;
		return localPoint.x >= rect.xMin - padding
			&& localPoint.x <= rect.xMax + padding
			&& localPoint.y >= rect.yMin - padding
			&& localPoint.y <= rect.yMax + padding;
	}
}
