using System;
using System.Collections.Generic;
using System.Threading;

using FLImagingCLR;
using FLImagingCLR.Base;
using FLImagingCLR.Foundation;
using FLImagingCLR.GUI;
using FLImagingCLR.ThreeDim;
using FLImagingCLR.ThreeDim.SpacePlanning;

namespace FLImagingExamplesCSharp
{
	class SpacePlanningDynamicSP
	{
		public static void ErrorPrint(CResult cResult, string str)
		{
			if(str.Length > 1)
				Console.WriteLine(str);

			Console.WriteLine("Error code : {0}\nError name : {1}\n", cResult.GetResultCode(), cResult.GetString());
			Console.WriteLine("\n");
			Console.ReadKey();
		}

		[STAThread]
		static void Main(string[] args)
		{
			// You must call the following function once
			// before using any features of the FLImaging(R) library
			CLibraryUtilities.Initialize();

			// 3D 뷰 선언 // Declare 3D view
			CGUIView3D view3DResult = new CGUIView3D();

			CResult res = new CResult(EResult.UnknownError);

			do
			{
				// 알고리즘 객체 선언 // Declare algorithm object
				CSpacePlanningDynamicSP spacePlanningDynamicSP = new CSpacePlanningDynamicSP();

				// 팔레트 모서리의 월드 좌표와 적재 높이 설정 // Set world calibration points and stackable height
				if((res = spacePlanningDynamicSP.SetCalibrationPoint(ECalibrationCorner.LeftNear, new CFLPoint3<float>(100f, 200f, 0f))).IsFail() ||
				   (res = spacePlanningDynamicSP.SetCalibrationPoint(ECalibrationCorner.RightNear, new CFLPoint3<float>(112f, 200f, 0f))).IsFail() ||
				   (res = spacePlanningDynamicSP.SetCalibrationPoint(ECalibrationCorner.RightFar, new CFLPoint3<float>(112f, 210f, 0f))).IsFail() ||
				   (res = spacePlanningDynamicSP.SetPalletHeight(9f)).IsFail())
				{
					ErrorPrint(res, "Failed to configure pallet.\n");
					break;
				}

				// 중앙 흡착 그리퍼: 폭·깊이·높이 1.5, 1.5, 1.0, pivot 위 밑면 간격 0.5.
				// Centered suction gripper: width/depth/height 1.5, 1.5, 1.0; bottom offset 0.5 above the pivot.
				// 팔레트·아이템과 같은 단위이며 실제 그리퍼 치수에 맞춰 설정합니다.
				// Use the same units as the pallet/items and adjust these values to the actual gripper.
				if((res = spacePlanningDynamicSP.SetApproachClearanceBox(1.5f, 1.5f, 1f, .5f)).IsFail())
					break;

				// Item spec 설정 (수평 회전 허용) // Set item specs (horizontal rotation allowed)
				SItemSpec itemSpec1 = new SItemSpec(3f, 4f, 3f);
				SItemSpec itemSpec2 = new SItemSpec(4f, 3f, 3f);
				SItemSpec itemSpec3 = new SItemSpec(5f, 2f, 3f);

				if((res = spacePlanningDynamicSP.AddItemSpec(itemSpec1)).IsFail() ||
				   (res = spacePlanningDynamicSP.AddItemSpec(itemSpec2)).IsFail() ||
				   (res = spacePlanningDynamicSP.AddItemSpec(itemSpec3)).IsFail())
				{
					ErrorPrint(res, "Failed to add item spec.\n");
					break;
				}

				// Random sequence 파라미터 설정 // Set the random sequence parameters
				// itemChances: 각 아이템 타입의 상대적 출현 비율 // Relative appearance ratio of each item type
				// Lookahead: 다음 배치 결정 시 고려할 선택지 수 // Number of candidates to consider for next placement
				SRandomSequenceParameters parameters =
					SRandomSequenceParameters.CreateInfinite(new List<float>() { 4f, 3f, 2f }, 1);

				if((res = spacePlanningDynamicSP.SetRandomSequenceParameters(parameters)).IsFail())
				{
					ErrorPrint(res, "Failed to set random sequence parameters.\n");
					break;
				}
				spacePlanningDynamicSP.EnableFallbackPolicy(true);

				// 전략 준비와 score evaluation을 분리 // Separate strategy preparation from score evaluation
				if((res = spacePlanningDynamicSP.EnableImmediateScoreEvaluation(false)).IsFail() ||
				   (res = spacePlanningDynamicSP.Learn()).IsFail())
				{
					ErrorPrint(res, "Failed to learn.\n");
					break;
				}

				if((res = spacePlanningDynamicSP.SetExecutionMode(EExecutionMode.EvaluateScore)).IsFail() ||
				   (res = spacePlanningDynamicSP.Execute()).IsFail())
				{
					ErrorPrint(res, "Failed to evaluate scores.\n");
					break;
				}

				if(!spacePlanningDynamicSP.HasValidOptimalStrategy())
				{
					ErrorPrint(new CResult(EResult.NoResult), "Score evaluation did not produce an optimal strategy.\n");
					break;
				}

				// 학습된 전략 중 최적 전략 선택 // Select the optimal strategy among learned strategies
				SSpacePlanningStrategyId optimalStrategyId = spacePlanningDynamicSP.GetOptimalStrategyId();

				if((res = spacePlanningDynamicSP.SelectStrategy(optimalStrategyId)).IsFail())
				{
					ErrorPrint(res, "Failed to select strategy.\n");
					break;
				}

				Console.WriteLine("Optimal strategy: group={0}, id={1}", optimalStrategyId.eGroup, optimalStrategyId.i32IDInStrategy);

				// 3D 뷰 생성 // Create 3D view
				if((res = view3DResult.Create(600, 0, 1200, 600)).IsFail())
				{
					ErrorPrint(res, "Failed to create the 3D view.\n");
					break;
				}

				view3DResult.SetRenderingTransparencyMode(ERenderingTransparencyMode.DepthPeelingOIT);
				view3DResult.SetRenderingResolutionScale(2);

				int i32ItemCount = spacePlanningDynamicSP.GetItemSpecCount();

				// 타이틀은 layer 0에 한 번만 그림 // Draw title once on layer 0
				// 매 스텝마다 갱신되는 상태 텍스트는 layer 1을 Clear 후 재작성 // Per-step status goes on layer 1, cleared each step
				view3DResult.GetLayer(0).DrawTextCanvas(new CFLPoint<double>(0, 0), "Dynamic SP - Interactive Placement", EColor.YELLOW, EColor.BLACK, 20);

				// 인터랙티브 모드 실행 // Run in interactive mode
				if((res = spacePlanningDynamicSP.SetExecutionMode(EExecutionMode.Interactive)).IsFail() ||
				   (res = spacePlanningDynamicSP.Execute()).IsFail())
				{
					ErrorPrint(res, "Failed to execute the algorithm.\n");
					break;
				}

				// 아이템 도착 시뮬레이션 (컨베이어 벨트 상황) // Simulate item arrival (conveyor belt scenario)
				// 아이템 타입을 무작위로 생성하여 팔레트가 꽉 찰 때까지 계속 배치
				// Randomly generate item types and keep placing until the pallet is full (EResult.FullOfCapacity)
				Random rng = new Random();
				List<SPlacementInfo> placementResults = new List<SPlacementInfo>();

				int i32ArrivalIdx = 0;
				int i32PlacedCount = 0;

				for(; ; )
				{
					if(!view3DResult.IsAvailable())
						break;

					int i32ItemType = rng.Next(0, i32ItemCount);

					// 아이템을 대기열에 추가하고 권장 위치에 자동 배치
					// Push item to queue and automatically place it at the recommended position
					SPlacementInfo placement = null;

					res = spacePlanningDynamicSP.PushAndPlace(i32ItemType, true, ref placement);

					++i32ArrivalIdx;

					if(res.IsFail())
					{
						if(res == new CResult(EResult.FullOfCapacity))
						{
							// 팔레트가 꽉 참 — 정상 종료 // Pallet is full — normal termination
							Console.WriteLine("Arrival {0}: pallet is full. Stopping.", i32ArrivalIdx);
							break;
						}
						// 예상치 못한 오류 // Unexpected error
						ErrorPrint(res, "Failed to push and place.\n");
						break;
					}

					++i32PlacedCount;

					// 배치 결과는 윗면 pivot의 월드 좌표 // Placement reports the top-face pivot in world coordinates
					Console.WriteLine("Arrival {0}: item {1}, rotation={2}, world pivot=[{3:F1}, {4:F1}, {5:F1}]",
						i32ArrivalIdx, placement.i32ItemIndex, placement.eRotation,
						placement.flpPosition.x, placement.flpPosition.y, placement.flpPosition.z);

					CFL3DObjectGroup flogItems = new CFL3DObjectGroup();
					if((res = spacePlanningDynamicSP.Get3DObject(ref flogItems)).IsFail())
					{
						ErrorPrint(res, "Failed to build world-space item objects.\n");
						break;
					}

					view3DResult.Lock();

					// 매 스텝마다 world-space 오브젝트로 뷰를 재구성
					// Rebuild the view with world-space objects on each step
					view3DResult.ClearObjects();

					for(int i = 0; i < flogItems.GetObjectCount(); ++i)
					{
						int i32ObjIndex = -1;
						view3DResult.PushObject(flogItems.GetObjectByIndex(i), ref i32ObjIndex);
						CGUIView3DObject obj = view3DResult.GetView3DObject(i32ObjIndex);
						if(obj != null)
							obj.SetOpacity(i == i32ItemCount ? 0.15f : 0.6f);
					}

					// 상태 텍스트는 layer 1에 매 스텝 Clear 후 재작성 // Clear layer 1 each step and redraw status text
					// 이 객체는 뷰에 속해있기 때문에 따로 해제할 필요가 없음 // This object belongs to the view and does not need to be released separately
					CGUIView3DLayer layer3DStatus = view3DResult.GetLayer(1);
					layer3DStatus.Clear();

					float f32TotalVolume = 0f;
					float f32UsedVolume = 0f;
					spacePlanningDynamicSP.GetCurrentVolumeUsage(ref f32TotalVolume, ref f32UsedVolume);
					float f32VolumeUsage = f32TotalVolume > 0f ? 100f * f32UsedVolume / f32TotalVolume : 0f;

					string strStatus = string.Format(
						"Arrival {0}  |  Placed: {1}  |  Volume Usage: {2:F1}% ({3:F1} / {4:F1})\nWorld-space rendering enabled",
						i32ArrivalIdx, i32PlacedCount, f32VolumeUsage, f32UsedVolume, f32TotalVolume);

					layer3DStatus.DrawTextCanvas(new CFLPoint<double>(0, 25), strStatus, EColor.YELLOW, EColor.BLACK, 16);

					// 첫 아이템 배치 시 카메라를 전체에 맞게 조정 // Fit camera to all objects on first placement
					if(i32PlacedCount == 1)
						view3DResult.ZoomFit();

					view3DResult.Unlock();

					// 이미지 뷰를 갱신 합니다. // Update image view
					view3DResult.Invalidate(true);

					// 배치 과정을 눈으로 확인할 수 있도록 잠시 대기 // Pause briefly so the placement process is visible
					CThreadUtilities.Sleep(600);
				}

				if(!view3DResult.IsAvailable())
					break;

				// 최종 결과 요약 출력 // Print final result summary
				{
					float f32TotalVolume = 0f;
					float f32UsedVolume = 0f;
					spacePlanningDynamicSP.GetCurrentVolumeUsage(ref f32TotalVolume, ref f32UsedVolume);
					float f32VolumeUsage = f32TotalVolume > 0f ? 100f * f32UsedVolume / f32TotalVolume : 0f;

					CGUIView3DLayer layer3DStatus = view3DResult.GetLayer(1);
					layer3DStatus.Clear();

					string strFinalInfo = string.Format("Done  |  Arrivals: {0}  |  Placed: {1}  |  Volume Usage: {2:F1}% ({3:F1} / {4:F1})", i32ArrivalIdx, i32PlacedCount, f32VolumeUsage, f32UsedVolume, f32TotalVolume);

					layer3DStatus.DrawTextCanvas(new CFLPoint<double>(0, 25), strFinalInfo, EColor.YELLOW, EColor.BLACK, 16);

					view3DResult.Invalidate(true);
				}

				// 3D 뷰가 종료될 때 까지 기다림 // Wait for the 3D view to close
				while(view3DResult.IsAvailable())
					CThreadUtilities.Sleep(1);
			}
			while(false);
		}
	}
}
