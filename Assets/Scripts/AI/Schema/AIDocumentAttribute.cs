using System;

/*
Marks the class of a whole JSON file that the AI Editor creates and edits
	path is under Assets/Resources: a folder ending in "/" holds one file per document, a file path is a single document
	listFile (in that folder) registers the documents: only listed files are loaded. appendOnly lists can never be reordered or shortened,
	since a document's position is its ID (ENTITY_LIST.txt)
	Metadata only: nothing reads it at runtime
*/
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public class AIDocumentAttribute : System.Attribute{
	public readonly string title;
	public readonly string path;
	public readonly string listFile;
	public readonly bool appendOnly;

	public AIDocumentAttribute(string title, string path, string listFile = null, bool appendOnly = false){
		this.title = title;
		this.path = path;
		this.listFile = listFile;
		this.appendOnly = appendOnly;
	}
}
