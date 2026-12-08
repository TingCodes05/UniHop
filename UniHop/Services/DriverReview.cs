using UniHop.Models;
using UniHop.Data;
using System.Text.Json;
namespace UniHop.Services;
public static class DriverReview
{
    public static readonly string[] Required = ["ProfilePicture","StudentId","OfferLetter","CarPhoto","DrivingLicence","VehicleRegistrationCard","Insurance","RoadTax"];
    public static string Label(string key) => key switch {"ProfilePicture"=>"Profile picture","StudentId"=>"Student ID card","OfferLetter"=>"Student offer letter","CarPhoto"=>"Vehicle photo","DrivingLicence"=>"Driving licence","VehicleRegistrationCard"=>"Vehicle Registration Card (VOC)","Insurance"=>"Insurance document","RoadTax"=>"Road tax document",_=>key};
    public static Dictionary<string,string> Read(DriverApplication? a)
    { try{return JsonSerializer.Deserialize<Dictionary<string,string>>(a?.ReviewJson??"{}")??new();} catch(JsonException){return new();} }
    public static Dictionary<string,string> Files(UniHopDb db,int id,DriverDocumentStore store,StudentIdImageStore ids,OfferLetterStore offers)
    {
        var result=new Dictionary<string,string>();
        foreach(var d in db.DriverDocuments.Where(x=>x.DriverId==id).ToList())
            if(Required.Contains(d.Kind)&&store.TryGetFile(d.StorageKey,out _))result[d.Kind]=d.StorageKey;
        var card=db.StudentIdDocuments.SingleOrDefault(x=>x.UserId==id);
        if(card!=null&&ids.TryGetFile(card.StorageKey,out _))result["StudentId"]=card.StorageKey;
        var offer=db.OfferLetterDocuments.SingleOrDefault(x=>x.UserId==id);
        if(offer!=null&&offers.TryGetFile(offer.StorageKey,out _))result["OfferLetter"]=offer.StorageKey;
        return result;
    }
    public static bool Verified(Dictionary<string,string> files, Dictionary<string,string> review,string kind) => files.TryGetValue(kind,out var key)&&review.TryGetValue(kind,out var reviewed)&&key==reviewed;
}
