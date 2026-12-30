# BeatWanko (Beat Saber 1.40.8 / 1.44.1)

Beat Saber 向けの **わんこそば式エンドレスチャレンジ MOD** です。1曲クリアするごとに次の曲を自動で矢継ぎ早に連続出題し、未所持の譜面は BeatSaver から自動ダウンロード・読み込みします。

- **オンラインランキング**: https://beatwanko.pages.dev/
- **対応ゲームバージョン**: Beat Saber `1.40.8` / `1.44.1`（Steam / Meta PCVR 両対応）
- **UI 言語**: ゲーム内 UI テキストは日本語ハードコード（日本語固定）です

## 4つのタブと主な機能（v1.2.2）

メイン画面の左メニュー「BeatWanko」から、**プリセット**・**ランキング**・**カスタム**・**設定** の 4 タブを切り替えられます。

### 1. プリセット（ランキング対象外）
- **公式プリセット 6 種**:
  - **JPOP 初級**: JPOP・アニソン・ボカロ／Easy〜Hard／NPS 1.5〜3.2／評価 80%+・Upvote 10+／Curated・Verified・2022年以降
  - **JPOP 中級**: JPOP・アニソン・ボカロ／Normal〜Expert／NPS 3.2〜5.2／評価 80%+・Upvote 10+
  - **JPOP 上級**: JPOP・アニソン・ボカロ／Hard〜Expert+／NPS 5.2〜8.5／評価 80%+・Upvote 10+
  - **全世界 初級**: 全ジャンル／Easy〜Hard／NPS 1.5〜3.2／評価 85%+・Upvote 20+／Curated・Verified・2022年以降
  - **全世界 中級**: 全ジャンル／Normal〜Expert／NPS 3.2〜5.2／評価 85%+・Upvote 20+
  - **全世界 上級**: 全ジャンル／Hard〜Expert+／NPS 5.2〜8.5／評価 85%+・Upvote 20+
  - 各プリセット横の「読込」ボタンで条件をカスタムタブへコピーして微調整できます。
- **マイプリセット**: カスタムタブの「💾 保存」から自分の条件に名前を付けて保存し、ワンクリックで開始・カスタムへ読込・削除できます。
- **Failしても次の曲へ** オプション（プリセット／カスタム共通）に対応しています。

### 2. オンラインランキング（常設＋期間限定対応）
全モディファイア OFF 固定・Noodle / Mapping Extensions 除外固定・Fail でチャレンジ終了（見た目設定やカラー設定は維持されます）。

常設ランキング 3 モードに加え、将来の期間限定ランキングに対応できる拡張可能な構成になっています（Web リーダーボードは Cloudflare Pages プロジェクト `beatwanko` → `https://beatwanko.pages.dev/` で公開）。

1. **無条件ランキング（Unconditional ☠）**: 全 BeatSaver 譜面からフィルタなしで完全ランダム出題（オンラインランキング対象）
2. **BLステップアップ（StepUpBL ★）**: BeatLeader Ranked（Standard 限定）★〜2台から★14+までの 13 曲を順番に攻略するチャレンジ（オンラインランキング対象。参加・送信には **v1.2.2 必須**。旧版からは BL 送信不可、他モードは従来通り）
3. **耐久ランキング（Endurance 💪）**: NPS 8.0 以下のみ・曲中ポーズ完全禁止の耐久チャレンジ（オンラインランキング対象）

> **旧 SSステップアップ（レガシー）**: 2026-12-31 24:00 JST をもって新規受付終了となります（終了前に開始したランは 24 時間の送信猶予で 2027-01-02 00:00 JST まで送信可能）。旧ボードは引き続きレガシーとして Web から閲覧できます。

### 3. カスタム詳細フィルター（ランキング対象外）
- 難易度上下限・ゲームモード（Characteristic）・所持状態（DL済み / 未所持）
- NPS・曲長・BPM・NJS（スライダー＋VRキーボード直接入力対応）
- ランク状態（ScoreSaber / BeatLeader / Any / Unranked）・ScoreSaber ★ / BeatLeader ★
- 高評価率（%）・最小 Upvote 数・公開年・Curated 限定・Verified Mapper 限定・AI自動生成譜面除外
- Mod 要件フィルター（Noodle Extensions / Mapping Extensions は導入状況の自動検出に対応、Chroma フィルタ対応）
- ジャンル複数選択（20種＋日本語タイトル救済）・マップスタイル複数選択（8種）・キーワード検索・リアルタイム該当曲数表示

## 前提 MOD / Requirements

- **BSIPA** (`^4.3.0`)
- **BSML** (`BeatSaberMarkupLanguage`)
- **SongCore**
- **SongDetailsCache**

## インストール / Installation

GitHub Releases からお使いの Beat Saber バージョンに対応する ZIP をダウンロードして解凍し、中の `Plugins/BeatWanko.dll` を Beat Saber フォルダ（`Plugins/`）へ配置してください。
（※ 本リポジトリ内のマニフェストは `1.40.8` 向けです。`1.44.1` をご利用の場合は必ず Releases の `bs1.44.1` 用 ZIP をご使用ください）

- **Beat Saber 1.40.8**: `BeatWanko_v1.2.2_bs1.40.8.zip`
- **Beat Saber 1.44.1**: `BeatWanko_v1.2.2_bs1.44.1.zip`

## 誤爆防止（蓋を閉じる操作 / v1.1.9〜）

曲間のインターバル画面では、左の「🍜 お椀（左手）」と右の「🥢 蓋（右手）」を **両手で同時に 0.5 秒長押し** することでチャレンジを終了できます。

## DL後安定ウェイト・自動安定検知（v1.1.9〜）

新規ダウンロード＆SongCore 登録の完了後、フレームレートなどが安定したら即スタートします（所持曲数とプレイリスト数に応じた強制スタート上限つき）。手動固定秒数への切替も可能で、すでに所持している曲には追加待機を行いません。
