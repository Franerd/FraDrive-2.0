package terabox

import (
 "bytes"
 "context"
 "encoding/json"
 "fmt"
 "net/http"
 "net/url"
 "regexp"
 "strconv"
 "strings"

 "github.com/rclone/rclone/backend/terabox/api"
 "github.com/rclone/rclone/fs"
)

var fraDirectRoot = regexp.MustCompile("^FraDrive-(Envio|QA24T)-[0-9a-f]{32}$")

func fraDirectName(s string) bool {
 return s != "" && s != "." && s != ".." && len(s) <= 220 &&
 !strings.ContainsAny(s, "/\\:\x00\r\n") && !strings.HasSuffix(s, ".") && !strings.HasSuffix(s, " ")
}

// A dedicated job folder isolates the temporary object from normal Explorer writes.
// Only the confirmed identity may be promoted. Never implement delete or overwrite here.
func (f *Fs) Command(ctx context.Context, name string, args []string, opt map[string]string) (any,error) {
 root := strings.Trim(f.root, "/")
 if len(opt)!=0 || !fraDirectRoot.MatchString(root) {
  return nil, fmt.Errorf("invalid job folder")
 }
 stat := func(leaf string) (*Object,error) {
  if !fraDirectName(leaf) { return nil,fmt.Errorf("invalid name") }
  obj,err:=f.NewObject(ctx,leaf)
  if err!=nil{return nil,err}
  o,ok:=obj.(*Object)
  if !ok || o.hash=="" {return nil,fmt.Errorf("missing checksum")}
  return o,nil
 }
 if name=="fra-stat" && len(args)==1 {
  obj,err:=stat(args[0]); if err!=nil{return nil,err}
  return map[string]any{"id":obj.ID(),"size":obj.Size(),"rawHash":obj.hash,"decodedHash":decodeMD5(obj.hash)},nil
 }
 if name=="fra-task" && len(args)==1 {
  id,err:=strconv.ParseInt(args[0],10,64)
  if err!=nil || id<=0{return nil,fmt.Errorf("invalid task")}
  req:=NewRequest(http.MethodGet,"/share/taskquery")
  req.Parameters.Set("taskid",strconv.FormatInt(id,10))
  var res api.ResponseTask
  if err=f.apiExec(ctx,req,&res);err!=nil{return nil,err}
  if err=res.Err();err!=nil{return nil,err}
  if res.Status!="running" && res.Status!="success" && res.Status!="failed" {return nil,fmt.Errorf("unknown task state")}
  if res.Status=="success" {
   for _,item:=range res.List {if item.Err()!=nil{return nil,item.Err()}}
  }
  return map[string]any{"status":res.Status},nil
 }
 if name!="fra-submit" || len(args)!=5 || args[0]!=".fradrive-incomplete" || !fraDirectName(args[1]) || args[1]==args[0] {
  return nil,fmt.Errorf("invalid submission")
 }
 obj,err:=stat(args[0]);if err!=nil{return nil,err}
 size,err:=strconv.ParseInt(args[3],10,64)
 if err!=nil || obj.ID()!=args[2] || obj.Size()!=size || size<=0 || size>4<<30 ||
  !(strings.EqualFold(obj.hash,args[4]) || strings.EqualFold(decodeMD5(obj.hash),args[4])) {
  return nil,fmt.Errorf("temporary identity mismatch")
 }
 if _,err=f.NewObject(ctx,args[1]);err==nil{return nil,fmt.Errorf("destination exists")}else if err!=fs.ErrorObjectNotFound{return nil,err}
 if f.jsToken=="" {if err=f.apiJsToken(ctx);err!=nil{return nil,err}}
 items:=[]api.OperationalItem{{Path:TBPath(f.opt.Enc.FromStandardPath(root+"/"+args[0])),Destination:TBPath(f.opt.Enc.FromStandardPath(root)),NewName:f.opt.Enc.FromStandardName(args[1]),OnDuplicate:"fail"}}
 payload,err:=json.Marshal(items);if err!=nil{return nil,err}
 request:=NewRequest(http.MethodPost,"/api/filemanager")
 request.Parameters.Set("opera","move")
 request.Parameters.Set("async","2")
 request.Parameters.Set("onnest","fail")
 request.Body=bytes.NewBufferString("filelist="+strings.ReplaceAll(url.QueryEscape(string(payload)),"+","%20"))
 var res api.ResponseOperational
 if err=f.apiExec(ctx,request,&res,true);err!=nil{return nil,err}
 if err=res.Err();err!=nil{return nil,err}
 for _,item:=range res.Info {if item.Err()!=nil{return nil,item.Err()}}
 // Return the provider's acknowledgement, without waiting for the remote task.
 return map[string]any{"taskId":strconv.FormatInt(res.TaskID,10),"accepted":true},nil
}
