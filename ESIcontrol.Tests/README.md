# ESIcontrol.Tests：機器なしの確認用テスト

ポンプ（NE-1000）・バルブ・NI-DAQ・カメラ・DMA に一切つながずに、ESIcontrol のシーケンスを最後まで動かし、
送る命令の列を確かめる。実験 PC の共有フォルダーには触れない（一時フォルダーに作る）。

## 実行

```
cd ESIcontrol.Tests
dotnet run -c Release            # 全部
dotnet run -c Release -- Push    # 名前に "Push" を含むテストだけ
```

- 必要なもの：.NET SDK（6 以降）。.NET Framework 4.7.2 の参照アセンブリは NuGet から自動で入る。NI-DAQmx は不要。
- 最後に `N / N 件成功` と出て、終了コード 0 なら成功。
- ESIcontrol.sln には入れていない（実機用のビルドには影響しない）。

## しくみ

- 本体のソース `..\ESIcontrol\*.cs` を、そのままコンパイルする（DinoRecorder.cs と Program.cs は除く）。
- NI-DAQmx の型は `Stubs/NiDaqmxStub.cs` の代用品。AO・DO に書いた値を `AO Dev4/ao1 1.15` のような文字列で記録する。
- ポンプとバルブは `Fakes.cs` の FakePump・FakeValve。実機と同じ命令文字列（`DIA 1.03`、`RAT 20 UM` など）を記録し、
  `DIA`・`VOL`・`DIS` の問い合わせには NE-1000 と同じ形（`[STX]00S1.030[ETX]`）で返す。
- カメラ（Camera/commands）と DMA（DMA/incoming）は、命令ファイルを done/ か error/ に移すだけの偽物（FakeFileService）。
- この版（feature/syringe-push-dma）はカメラまわりを変えていない。カメラの命令 JSON・待ち方・失敗時に止まる動きは変更前と同じ。

## 何を確かめているか

| ファイル | 内容 |
|---|---|
| LegacyBehaviorTests.cs | 既定の設定と既存の列だけの CSV（40c・43a）で、命令の列・CSV の読み込みの数値が変更前と同じ |
| SyringeTests.cs | シリンジの登録表、DIA の送信と読み返し、50 µL で VOL が µL・容量 50、補充量が 45 µL を超える CSV や流量が範囲外の CSV では開始しない |
| PushTests.cs | 先押し 4 µL・50 µL/min → 4.8 s、1.0 mL と 50 µL で同じ量・速さ・時間、VOL で止める方式、CSV の列のエラー |
| PrimeTests.cs | 送り込み：CSV の列、容量の 90% を超える量を等分して何回かに分ける、命令の列（HV はオフのまま）、流量が範囲外なら開始しない、例の CSV（data/example_50uL_1uLmin_prime.csv）が最後まで動く |

## 追加した設定と CSV の列（どれも、なければ今と同じ動き）

| 場所 | 名前 | 既定 | 意味 |
|---|---|---|---|
| syringes.json | 登録表 | legacy_5.0 | 画面の「Syringe」で選ぶ。例：`Hamilton_50uL`（内径 1.03 mm、50 µL） |
| conditions.csv | pushVolumeUl, pushRateUlMin | （列なし） | 先押しの量 [µL] と速さ [µL/min]。2 列そろったときだけ有効。例：4, 20 → 12 s |
| App.config | PushStopMode | Time | Volume にすると、先押しを VOL でポンプ自身に止めさせる |
| conditions.csv | primeVolumeUl, primeRateUlMin | （列なし） | 送り込み：その条件の補充の前に、別の回として「補充 → 管側へ押す」を行い、管を液で満たす。1 回の量が容量の 90% を超えるときは等分して何回かに分ける。HV はオフのまま。例：最初の行だけ 3.4, 40 |

条件ごとの記録は `<共有フォルダー>\Logs\ESIcontrol\conditions_<実験ID>.jsonl`（1 条件 1 行）。
