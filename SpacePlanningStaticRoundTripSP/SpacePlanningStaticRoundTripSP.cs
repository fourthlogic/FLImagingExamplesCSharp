using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;

using FLImagingCLR;
using FLImagingCLR.Base;
using FLImagingCLR.Foundation;
using FLImagingCLR.GUI;
using FLImagingCLR.ThreeDim;
using FLImagingCLR.ThreeDim.SpacePlanning;

// SpacePlanningStaticSP 고급 예제: top item 만 한 개씩 반대편 팔레트로 옮긴 뒤 다시 되돌립니다.
// Advanced SpacePlanningStaticSP example: move only top-pickable items to the other pallet and back.
// 모든 품목은 수평 회전을 허용하며, world Z축이 위를 향합니다.
// All items allow horizontal rotation; the world Z axis points upward.
// 상단 물품 집기 판정은 그리퍼의 수평 영역이 아이템 안에 들어오는 이 예제의 설정을 전제로 합니다.
// The top-item picking check assumes the gripper footprint stays inside each item, as configured here.

namespace FLImagingExamplesCSharp
{
	class SpacePlanningStaticRoundTripSP
	{
		// 배치된 물품 하나. flpMin/flpMax 는 회전 적용 후 영역 // Placed item; flpMin/flpMax store rotated bounds
		class SItemInstance
		{
			public int i32ItemSpecIndex;
			public SPlacementInfo placement;
			public CFLPoint3<float> flpMin;
			public CFLPoint3<float> flpMax;
		}

		// 이 예제의 팔레트는 world 축과 나란합니다. // The example pallets are aligned with the world axes.
		static SItemInstance MakeItemInstance(List<SItemSpec> listItemSpecs, SPlacementInfo placement)
		{
			SItemSpec itemSpec = listItemSpecs[placement.i32ItemIndex];
			bool bRotated = placement.eRotation == EItemRotation.CounterClockwise90 || placement.eRotation == EItemRotation.Clockwise90;
			float f32Width = bRotated ? itemSpec.f32Depth : itemSpec.f32Width;
			float f32Depth = bRotated ? itemSpec.f32Width : itemSpec.f32Depth;
			float f32OffsetX = itemSpec.f32PivotOffsetX;
			float f32OffsetY = itemSpec.f32PivotOffsetY;

			switch(placement.eRotation)
			{
			case EItemRotation.CounterClockwise90:
				f32OffsetX = -itemSpec.f32PivotOffsetY;
				f32OffsetY = itemSpec.f32PivotOffsetX;
				break;
			case EItemRotation.CounterClockwise180:
				f32OffsetX = -itemSpec.f32PivotOffsetX;
				f32OffsetY = -itemSpec.f32PivotOffsetY;
				break;
			case EItemRotation.Clockwise90:
				f32OffsetX = itemSpec.f32PivotOffsetY;
				f32OffsetY = -itemSpec.f32PivotOffsetX;
				break;
			}

			SItemInstance instance = new SItemInstance();
			instance.i32ItemSpecIndex = placement.i32ItemIndex;
			instance.placement = placement;
			instance.flpMin = new CFLPoint3<float>(placement.flpPosition.x - f32OffsetX - f32Width / 2,
				placement.flpPosition.y - f32OffsetY - f32Depth / 2, placement.flpPosition.z - itemSpec.f32Height);
			instance.flpMax = new CFLPoint3<float>(instance.flpMin.x + f32Width,
				instance.flpMin.y + f32Depth, placement.flpPosition.z);
			return instance;
		}

		// lower 위에 upper 가 얹혀 있는지 판정 // Check whether upper rests on lower
		static bool IsBelow(SItemInstance lower, SItemInstance upper)
		{
			bool bXOverlap = (lower.flpMin.x < upper.flpMax.x) && (upper.flpMin.x < lower.flpMax.x);
			bool bYOverlap = (lower.flpMin.y < upper.flpMax.y) && (upper.flpMin.y < lower.flpMax.y);
			bool bUpperIsAbove = upper.flpMin.z >= lower.flpMax.z - 0.001f;

			return bXOverlap && bYOverlap && bUpperIsAbove;
		}

		// 한 팔레트의 배치 상태와 상단 물품 판정용 CountAbove // Pallet placement state and CountAbove for top-item checks
		class SPalletState
		{
			public List<SItemInstance> listItems = new List<SItemInstance>();
			public List<int> listCountAbove = new List<int>();

			public void Clear()
			{
				listItems.Clear();
				listCountAbove.Clear();
			}

			// 물품을 추가하고 아래 물품들의 CountAbove 갱신 // Add an item and update CountAbove of items below it
			public void AddInstance(SItemInstance instance)
			{
				for(int i = 0; i < listItems.Count; ++i)
				{
					if(IsBelow(listItems[i], instance))
						listCountAbove[i]++;
				}

				listItems.Add(instance);
				listCountAbove.Add(0);
			}

			// 지정 타입의 상단 물품을 제거하고 새로 드러난 상단 인덱스를 반환 // Remove one top item and return newly exposed tops
			public CResult RemovePickableOfType(int i32ItemSpecIndex, List<int> listNewlyPickable)
			{
				int i32Found = -1;
				for(int j = 0; j < listItems.Count; ++j)
				{
					if(listItems[j].i32ItemSpecIndex == i32ItemSpecIndex && listCountAbove[j] == 0)
					{
						i32Found = j;
						break;
					}
				}

				if(i32Found < 0)
					return new CResult(EResult.DoesNotExist);

				SItemInstance removed = listItems[i32Found];
				listItems.RemoveAt(i32Found);
				listCountAbove.RemoveAt(i32Found);

				for(int i = 0; i < listItems.Count; ++i)
				{
					if(IsBelow(listItems[i], removed))
					{
						int i32Old = listCountAbove[i];
						listCountAbove[i]--;

						if(i32Old == 1)
							listNewlyPickable.Add(i);
					}
				}

				return new CResult(EResult.OK);
			}
		}

		public static void ErrorPrint(CResult cResult, string str)
		{
			if(str.Length > 1)
				Console.WriteLine(str);

			Console.WriteLine("Error code : {0}\nError name : {1}\n", cResult.GetResultCode(), cResult.GetString());
			Console.WriteLine("\n");
			Console.ReadKey();
		}

		// 캐시가 기준 파일보다 최신인지 확인 // Check whether the cache is newer than the reference file
		static bool IsCacheUpToDate(string strCache, string strReference)
		{
			if(!File.Exists(strCache))
				return false;

			if(!File.Exists(strReference))
				return false;

			return File.GetLastWriteTimeUtc(strCache) > File.GetLastWriteTimeUtc(strReference);
		}

		// 동일 사양으로 알고리즘 구성 및 학습 // Configure and learn with identical specs
		static CResult ConfigureAndLearn(CSpacePlanningStaticSP spacePlanningStaticSP, CFLPoint3<float> flpPalletSize, float f32WorldXOffset,
		                                 List<SItemSpec> listItemSpecs, List<int> listItemCounts)
		{
			CResult res = new CResult(EResult.UnknownError);

			do
			{
				// 재학습 시 사양 중복 추가 방지 // Avoid duplicated specs on re-learn
				spacePlanningStaticSP.Clear();

				if((res = spacePlanningStaticSP.SetCalibrationPoint(ECalibrationCorner.LeftNear, new CFLPoint3<float>(f32WorldXOffset, 0, 0))).IsFail() ||
				   (res = spacePlanningStaticSP.SetCalibrationPoint(ECalibrationCorner.RightNear, new CFLPoint3<float>(f32WorldXOffset + flpPalletSize.x, 0, 0))).IsFail() ||
				   (res = spacePlanningStaticSP.SetCalibrationPoint(ECalibrationCorner.RightFar, new CFLPoint3<float>(f32WorldXOffset + flpPalletSize.x, flpPalletSize.y, 0))).IsFail() ||
				   (res = spacePlanningStaticSP.SetPalletHeight(flpPalletSize.z)).IsFail())
					break;

				// 중앙 흡착 그리퍼: 폭·깊이·높이 1.5, 1.5, 1.0, pivot 위 밑면 간격 0.5.
				// Centered suction gripper: width/depth/height 1.5, 1.5, 1.0; bottom offset 0.5 above the pivot.
				// 팔레트·아이템과 같은 단위이며 실제 그리퍼 치수에 맞춰 설정합니다.
				// Use the same units as the pallet/items and adjust these values to the actual gripper.
				if((res = spacePlanningStaticSP.SetApproachClearanceBox(1.5f, 1.5f, 1f, .5f)).IsFail())
					break;

				bool bFailed = false;
				foreach(SItemSpec itemSpec in listItemSpecs)
				{
					if((res = spacePlanningStaticSP.AddItemSpec(itemSpec)).IsFail())
					{
						bFailed = true;
						break;
					}
				}

				if(bFailed)
					break;

				SStaticListParameters parameters = new SStaticListParameters(listItemCounts);
				if((res = spacePlanningStaticSP.SetStaticListParameters(parameters)).IsFail() ||
				   (res = spacePlanningStaticSP.EnableImmediateScoreEvaluation(false)).IsFail())
					break;

				if((res = spacePlanningStaticSP.Learn()).IsFail() ||
				   (res = spacePlanningStaticSP.SetExecutionMode(EExecutionMode.EvaluateScore)).IsFail() ||
				   (res = spacePlanningStaticSP.Execute()).IsFail())
					break;

				if(!spacePlanningStaticSP.HasValidOptimalStrategy())
					res = new CResult(EResult.NoResult);
			}
			while(false);

			return res;
		}

		// 캐시가 유효하면 Load, 아니면 Learn 후 Save // Load a valid cache, otherwise learn and save
		static CResult LearnOrLoadModel(CSpacePlanningStaticSP spacePlanningStaticSP, string strCache, string strSource,
		                                CFLPoint3<float> flpPalletSize, float f32WorldXOffset, List<SItemSpec> listItemSpecs, List<int> listItemCounts)
		{
			CResult res = new CResult(EResult.UnknownError);

			// 캐시가 소스보다 최신이면 학습 결과를 불러옴 // Load the learned result from a newer cache
			if(IsCacheUpToDate(strCache, strSource))
			{
				res = spacePlanningStaticSP.Load(strCache);

				// PartialOK 는 파라미터만 로드된 상태이므로 재학습 필요 // PartialOK means parameters were loaded but learning is required
				if(res.IsOK() && spacePlanningStaticSP.IsLearned() && spacePlanningStaticSP.HasValidOptimalStrategy())
				{
					Console.WriteLine("Loaded cached model: {0}", strCache);
					return res;
				}
			}

			// ConfigureAndLearn 이 Clear 하므로 부분 로드 상태여도 안전 // ConfigureAndLearn clears any partial-load state
			if((res = ConfigureAndLearn(spacePlanningStaticSP, flpPalletSize, f32WorldXOffset, listItemSpecs, listItemCounts)).IsFail())
				return res;

			// 저장 실패는 예제 진행에 치명적이지 않으므로 경고만 출력 // Save failure is non-fatal for this example
			CResult resSave = spacePlanningStaticSP.Save(strCache);
			if(resSave.IsFail())
				Console.WriteLine("Warning: failed to cache model ({0}): {1}", strCache, resSave.GetString());
			else
				Console.WriteLine("Learned and cached model: {0}", strCache);

			return res;
		}

		// 수동으로 관리하는 배치를 재생하여 world 객체 생성 // Replay manually tracked placements as world objects
		static CResult BuildPalletObjects(CSpacePlanningStaticSP source, SPalletState pallet, ref CFL3DObjectGroup flog)
		{
			using(CSpacePlanningStaticSP replay = new CSpacePlanningStaticSP())
			{
				CResult res = replay.Assign(source);
				if(res.IsFail())
					return res;
				if((res = replay.ClearInteractiveStates()).IsFail() ||
				   (res = replay.SetExecutionMode(EExecutionMode.Interactive)).IsFail() ||
				   (res = replay.SelectStrategy(new SSpacePlanningStrategyId(EStrategyGroup.Online, 0))).IsFail() ||
				   (res = replay.Execute()).IsFail())
					return res;

				foreach(SItemInstance item in pallet.listItems)
				{
					if((res = replay.PushItem(item.placement.i32ItemIndex, 1)).IsFail() ||
					   (res = replay.AddPlacement(item.placement)).IsFail())
						return res;
				}
				return replay.Get3DObject(ref flog);
			}
		}

		// 팔레트와 배치된 품목을 뷰에 그리기 // Draw the pallet and placed items into the view
		static CResult PushPalletToView(CGUIView3D view3D, CSpacePlanningStaticSP source, SPalletState pallet)
		{
			CFL3DObjectGroup flog = new CFL3DObjectGroup();
			CResult res = BuildPalletObjects(source, pallet, ref flog);
			if(res.IsFail())
				return res;
			int i32PalletIndex = source.GetItemSpecCount();
			for(int i = i32PalletIndex; i < flog.GetObjectCount(); ++i)
			{
				int i32ObjIndex = 0;
				if((res = view3D.PushObject(flog.GetObjectByIndex(i), ref i32ObjIndex)).IsFail())
					return res;
				CGUIView3DObject obj = view3D.GetView3DObject(i32ObjIndex);
				if(obj != null)
					obj.SetOpacity(i == i32PalletIndex ? 0.15f : 0.6f);
			}
			return res;
		}

		// source 의 상단 물품을 dstAlg 추천 위치로 모두 이송 // Move all top-pickable source items to destination recommendations
		static CResult TransferAllItems(SPalletState srcPallet, CSpacePlanningStaticSP dstAlg, SPalletState dstPallet,
		                                List<SItemSpec> listItemSpecs, string strLabel, Func<CResult> fnOnStep)
		{
			CResult res = new CResult(EResult.UnknownError);

			if((res = dstAlg.ClearInteractiveStates()).IsFail())
				return res;

			if((res = dstAlg.SetExecutionMode(EExecutionMode.Interactive)).IsFail() ||
			   (res = dstAlg.Execute()).IsFail())
				return res;

			// 현재 상단 물품을 목적지 대기열에 추가 // Push currently top-pickable items into the destination queue
			for(int i = 0; i < srcPallet.listItems.Count; ++i)
			{
				if(srcPallet.listCountAbove[i] != 0)
					continue;

				if((res = dstAlg.PushItem(srcPallet.listItems[i].i32ItemSpecIndex, 1)).IsFail())
					return res;
			}

			int i32Step = 0;
			while(srcPallet.listItems.Count > 0)
			{
				// 목적지 추천 물품/위치 조회 // Get the next destination recommendation
				SPlacementInfo placement = null;
				if((res = dstAlg.GetRecommendedNextPlacement(ref placement)).IsFail())
					break;

				// 목적지에 추천 위치 그대로 배치 // Place into the destination at the recommended position
				if((res = dstAlg.AddPlacement(placement)).IsFail())
					return res;

				dstPallet.AddInstance(MakeItemInstance(listItemSpecs, placement));

				// 같은 타입의 상단 물품 제거 // Remove a top item of the recommended type
				List<int> listNewlyPickable = new List<int>();
				if((res = srcPallet.RemovePickableOfType(placement.i32ItemIndex, listNewlyPickable)).IsFail())
					return res;

				bool bFailed = false;
				foreach(int i32Idx in listNewlyPickable)
				{
					if((res = dstAlg.PushItem(srcPallet.listItems[i32Idx].i32ItemSpecIndex, 1)).IsFail())
					{
						bFailed = true;
						break;
					}
				}

				if(bFailed)
					break;

				++i32Step;
				Console.WriteLine("[{0}] step {1,2}: picked item type {2} -> placed at world [{3:F1}, {4:F1}, {5:F1}]  (source left: {6})",
					strLabel, i32Step, placement.i32ItemIndex,
					placement.flpPosition.x, placement.flpPosition.y, placement.flpPosition.z,
					srcPallet.listItems.Count);

				if(fnOnStep != null && (res = fnOnStep()).IsFail())
					return res;
			}

			return res;
		}

		[STAThread]
		static void Main(string[] args)
		{
			// FLImaging(R) 라이브러리 사용 전 반드시 한 번 호출
			// Must be called once before using any FLImaging(R) features.
			CLibraryUtilities.Initialize();

			// 3D 뷰 선언 // Declare 3D view
			CGUIView3D view3DResult = new CGUIView3D();

			CResult res = new CResult(EResult.UnknownError);

			do
			{
				// 물품 사양과 개수 설정 // Set item specs and counts
				List<SItemSpec> listItemSpecs = new List<SItemSpec>();
				listItemSpecs.Add(new SItemSpec(3f, 4f, 3f));
				listItemSpecs.Add(new SItemSpec(2f, 5.9f, 4.3f));
				listItemSpecs.Add(new SItemSpec(4f, 3.5f, 3f));
				listItemSpecs.Add(new SItemSpec(5f, 2.5f, 3f));

				List<int> listItemCounts = new List<int>() { 4, 3, 3, 3 };

				CFLPoint3<float> flpPalletSizeA = new CFLPoint3<float>(9f, 10f, 12f);
				CFLPoint3<float> flpPalletSizeB = new CFLPoint3<float>(10f, 9f, 11f);

				// A/B 팔레트를 서로 다른 사양으로 학습 // Learn pallets A/B with different specs
				CSpacePlanningStaticSP spacePlanningStaticSPA = new CSpacePlanningStaticSP();
				CSpacePlanningStaticSP spacePlanningStaticSPB = new CSpacePlanningStaticSP();

				// 모델 캐시 파일 설정 // Set model cache files
				string strSource = Assembly.GetExecutingAssembly().Location;
				string strCacheA = string.Format("SpacePlanningStaticRoundTrip_A.{0}", spacePlanningStaticSPA.GetFileExtension());
				string strCacheB = string.Format("SpacePlanningStaticRoundTrip_B.{0}", spacePlanningStaticSPB.GetFileExtension());

				if((res = LearnOrLoadModel(spacePlanningStaticSPA, strCacheA, strSource, flpPalletSizeA, 0f, listItemSpecs, listItemCounts)).IsFail())
				{
					ErrorPrint(res, "Failed to prepare model for pallet A.\n");
					break;
				}

				if((res = LearnOrLoadModel(spacePlanningStaticSPB, strCacheB, strSource, flpPalletSizeB, 18f, listItemSpecs, listItemCounts)).IsFail())
				{
					ErrorPrint(res, "Failed to prepare model for pallet B.\n");
					break;
				}

				// 학습 결과로 A 의 초기 적재 상태 구성 // Build initial pallet A state from learned placements
				SPalletState palletA = new SPalletState();
				SPalletState palletB = new SPalletState();

				List<SPlacementInfo> listLearnedA = new List<SPlacementInfo>();
				if((res = spacePlanningStaticSPA.GetLearnedPlacements(ref listLearnedA)).IsFail())
				{
					ErrorPrint(res, "Failed to get learned placements for pallet A.\n");
					break;
				}

				foreach(SPlacementInfo p in listLearnedA)
				{
					palletA.AddInstance(MakeItemInstance(listItemSpecs, p));
				}

				// 3D 뷰 생성 // Create 3D view
				if((res = view3DResult.Create(600, 0, 1300, 650)).IsFail())
				{
					ErrorPrint(res, "Failed to create the 3D view.\n");
					break;
				}

				view3DResult.SetRenderingTransparencyMode(ERenderingTransparencyMode.DepthPeelingOIT);
				view3DResult.SetRenderingResolutionScale(2);

				view3DResult.GetLayer(0).DrawTextCanvas(
					new CFLPoint<double>(0, 0), "Static SP Round Trip - pick top items only", EColor.YELLOW, EColor.BLACK, 20);

				bool bZoomFitted = false;

				// 매 스텝 두 팔레트 다시 그리기 // Redraw both pallets on each step
				Func<CResult> fnRender = delegate()
				{
					if(!view3DResult.IsAvailable())
						return new CResult(EResult.NoResult);

					view3DResult.Lock();
					view3DResult.ClearObjects();

					CResult resRender = PushPalletToView(view3DResult, spacePlanningStaticSPA, palletA);
					if(resRender.IsOK())
						resRender = PushPalletToView(view3DResult, spacePlanningStaticSPB, palletB);

					if(!bZoomFitted)
					{
						view3DResult.ZoomFit();
						bZoomFitted = true;
					}

					view3DResult.Unlock();
					view3DResult.Invalidate(true);

					CThreadUtilities.Sleep(500);
					return resRender;
				};

				// 초기 상태 표시 // Show the initial state
				if((res = fnRender()).IsFail())
				{
					ErrorPrint(res, "Failed to render pallets.");
					break;
				}

				// A -> B 이송 // Transfer A -> B
				Console.WriteLine("Starting transfer A->B.");
				if((res = TransferAllItems(palletA, spacePlanningStaticSPB, palletB, listItemSpecs, "A->B", fnRender)).IsFail())
				{
					if(view3DResult.IsAvailable())
						ErrorPrint(res, "Transfer A->B failed.\n");
					break;
				}

				Console.WriteLine("A->B complete. Switching to B->A after 2 seconds.");
				CThreadUtilities.Sleep(2000);

				// B -> A 이송 (왕복) // Transfer B -> A (round trip)
				Console.WriteLine("Starting transfer B->A.");
				if((res = TransferAllItems(palletB, spacePlanningStaticSPA, palletA, listItemSpecs, "B->A", fnRender)).IsFail())
				{
					if(view3DResult.IsAvailable())
						ErrorPrint(res, "Transfer B->A failed.\n");
					break;
				}

				Console.WriteLine("Round trip complete.");

				// 3D 뷰가 종료될 때 까지 기다림 // Wait for the 3D view to close
				while(view3DResult.IsAvailable())
					CThreadUtilities.Sleep(1);
			}
			while(false);
		}
	}
}
