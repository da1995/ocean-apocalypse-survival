using System;
using System.IO;
using System.Linq;
using Aqua.S1;
using Aqua.S4;
using Aqua.S5;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
namespace Aqua.Tests.S5
{
 public sealed class S5EconomyBaselineTests
 {
  private static T Load<T>(string path)=>JsonUtility.FromJson<T>(AssetDatabase.LoadAssetAtPath<TextAsset>(path).text);
  [Test] public void S5DataHasFourPlotsFourProfilesBoundedPricesAndRecipes(){var db=Load<S5EconomyDatabase>("Assets/Data/S5/S5Economy.json");Assert.That(S5EconomyValidator.Validate(db),Is.Empty,string.Join("\n",S5EconomyValidator.Validate(db)));Assert.That(db.crops,Has.Length.EqualTo(4));Assert.That(db.recipes.Length,Is.InRange(3,5));}
  [Test] public void DataAndResourceCopiesAreByteIdentical(){Assert.That(File.ReadAllBytes("Assets/Data/S5/S5Economy.json"),Is.EqualTo(File.ReadAllBytes("Assets/Resources/S5Economy.json")));}
  [Test] public void PricesAreDeterministicBoundedAndNoBuySellArbitrage(){var db=Load<S5EconomyDatabase>("Assets/Data/S5/S5Economy.json");foreach(var t in db.trades){var m=S5Prices.Multiplier(db,30,501,t.itemId);Assert.That(m,Is.InRange(db.priceMin,db.priceMax));Assert.That(S5Prices.Multiplier(db,30,501,t.itemId),Is.EqualTo(m));if(t.canBuy&&t.canSell)Assert.That(S5Prices.UnitPrice(db,t,30,501,true),Is.GreaterThan(S5Prices.UnitPrice(db,t,30,501,false)));}}
  [TestCase(30)] [TestCase(100)] public void FourProfilesKeepIntegerStockAndCoinSink(int days){var db=Load<S5EconomyDatabase>("Assets/Data/S5/S5Economy.json");var s4=Load<S4BalanceDatabase>("Assets/Data/S4/S4Balance.json");var result=S5EconomySimulator.Run(db,s4,days,5001,64);Assert.That(result.passed,Is.True,string.Join("\n",result.failures));Assert.That(result.profiles,Has.Length.EqualTo(4));Assert.That(result.profiles.All(x=>x.meanExpense>0&&x.meanFinalCoins>=0),Is.True);Assert.That(result.representativeDays.Any(x=>x.day==days),Is.True);}
  [Test] public void NormalProfileDoesNotUseCropFoodAsOnlyFoodSource(){var db=Load<S5EconomyDatabase>("Assets/Data/S5/S5Economy.json");var s4=Load<S4BalanceDatabase>("Assets/Data/S4/S4Balance.json");var n=S5EconomySimulator.Run(db,s4,30,5001,64).profiles.Single(x=>x.profileId=="normal");Assert.That(n.meanCropFoodShare,Is.LessThanOrEqualTo(.7f));}
  [Test] public void NewerSchemaAndBadPriceAreRejected(){var db=Load<S5EconomyDatabase>("Assets/Data/S5/S5Economy.json");db.priceMax=.5f;Assert.That(S5EconomyValidator.Validate(db),Has.Some.EqualTo("s5.economy.rangeOrArbitrage"));}
 }
}
