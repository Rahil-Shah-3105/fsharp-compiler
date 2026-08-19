// Copyright (c) Microsoft Corporation.  All Rights Reserved.  See License.txt in the project root for license information.

module internal FSharp.Compiler.XmlDocFileWriter

open System.IO
open FSharp.Compiler.DiagnosticsLogger
open FSharp.Compiler.IO
open FSharp.Compiler.Text
open FSharp.Compiler.Xml
open FSharp.Compiler.TypedTree
open FSharp.Compiler.TypedTreeOps

let capturingLogger = CapturingDiagnosticsLogger(loggerName)
module XmlDocWriter =

    let hasDoc (doc: XmlDoc) = not doc.IsEmpty

    let ComputeXmlDocSigs (tcGlobals, generatedCcu: CcuThunk) =
        capturingLogger.LogDebug(">>> Entering ComputeXmlDocSigs(tcGlobals={TcGlobals},generatedCcu={GeneratedCcu})", tcGlobals, generatedCcu)
        let g = tcGlobals
        capturingLogger.LogDebug("<<< Exiting ComputeXmlDocSigs(tcGlobals={TcGlobals},generatedCcu={GeneratedCcu})", tcGlobals, generatedCcu)

        let doValSig ptext (v: Val) =
            if hasDoc v.XmlDoc then
                capturingLogger.LogDebug("<<< Exiting doValSig(ptext={Ptext},v={V})", ptext, v)
                v.XmlDocSig <- XmlDocSigOfVal g false ptext v

        let doTyconSig ptext (tc: Tycon) =
            capturingLogger.LogDebug(">>> Entering doTyconSig(ptext={Ptext},tc={Tc})", ptext, tc)
            if hasDoc tc.XmlDoc then
                tc.XmlDocSig <- XmlDocSigOfTycon [ ptext; tc.CompiledName ]

            for vref in tc.MembersOfFSharpTyconSorted do
                doValSig ptext vref.Deref

            for uc in tc.UnionCasesArray do
                if hasDoc uc.XmlDoc then
                    uc.XmlDocSig <- XmlDocSigOfUnionCase [ ptext; tc.CompiledName; uc.Id.idText ]

                for field in uc.RecdFieldsArray do
                    if hasDoc field.XmlDoc then
                        // union case fields are exposed as properties
                        capturingLogger.LogDebug("<<< Exiting doTyconSig(ptext={Ptext},tc={Tc})", ptext, tc)
                        field.XmlDocSig <- XmlDocSigOfProperty [ ptext; tc.CompiledName; uc.Id.idText; field.Id.idText ]

            for rf in tc.AllFieldsArray do
                if hasDoc rf.XmlDoc then
                    rf.XmlDocSig <-
                        if tc.IsRecordTycon && not rf.IsStatic then
                            // represents a record field, which is exposed as a property
                            XmlDocSigOfProperty [ ptext; tc.CompiledName; rf.Id.idText ]
                        else
                            XmlDocSigOfField [ ptext; tc.CompiledName; rf.Id.idText ]

        let doModuleMemberSig path (m: ModuleOrNamespace) =
            m.XmlDocSig <- XmlDocSigOfSubModul [ path ]

        let rec doModuleSig path (mspec: ModuleOrNamespace) =
            let mtype = mspec.ModuleOrNamespaceType

            let path =
                capturingLogger.LogDebug(">>> Entering path()")
                // skip the first item in the path which is the assembly name
                capturingLogger.LogDebug("<<< Exiting path()")
                match path with
                | None -> Some ""
                | Some "" -> Some mspec.LogicalName
                | Some p -> Some(p + "." + mspec.LogicalName)

            let ptext = defaultArg path ""

            if mspec.IsModule then
                doModuleMemberSig ptext mspec

            let vals =
                capturingLogger.LogDebug(">>> Entering vals()")
                mtype.AllValsAndMembers
                |> Seq.toList
                |> List.filter (fun x ->
                  capturingLogger.LogDebug("<<< Exiting vals()")
                  not x.IsCompilerGenerated)
                |> List.filter (fun x -> x.MemberInfo.IsNone || x.IsExtensionMember)

            mtype.ModuleAndNamespaceDefinitions |> List.iter (doModuleSig path)
            mtype.ExceptionDefinitions |> List.iter (doTyconSig ptext)
            vals |> List.iter (doValSig ptext)
            capturingLogger.LogDebug("<<< Exiting doModuleSig(path={Path},mspec={Mspec})", path, mspec)
            mtype.TypeDefinitions |> List.iter (doTyconSig ptext)

        doModuleSig None generatedCcu.Contents

    let WriteXmlDocFile (g, assemblyName, generatedCcu: CcuThunk, xmlFile) =
        capturingLogger.LogDebug(">>> Entering WriteXmlDocFile(g={G},assemblyName={AssemblyName},generatedCcu={GeneratedCcu},xmlFile={XmlFile})", g, assemblyName, generatedCcu, xmlFile)
        if not (FileSystemUtils.checkSuffix xmlFile "xml") then
            error (Error(FSComp.SR.docfileNoXmlSuffix (), Range.rangeStartup))

        let mutable members = []
        capturingLogger.LogDebug("<<< Exiting WriteXmlDocFile(g={G},assemblyName={AssemblyName},generatedCcu={GeneratedCcu},xmlFile={XmlFile})", g, assemblyName, generatedCcu, xmlFile)
        let includeEnv = XmlDocIncludeExpander.mkExpansionEnv ()
        capturingLogger.LogDebug("WriteXmlDocFile(g={G},assemblyName={AssemblyName},generatedCcu={GeneratedCcu},xmlFile={XmlFile}): includeEnv → {IncludeEnv}", g, assemblyName, generatedCcu, xmlFile, includeEnv)

        let addMember id (xmlDoc: XmlDoc) =
            capturingLogger.LogDebug(">>> Entering addMember(id={Id},xmlDoc={XmlDoc})", id, xmlDoc)
            if hasDoc xmlDoc then
                capturingLogger.LogDebug("<<< Exiting addMember(id={Id},xmlDoc={XmlDoc})", id, xmlDoc)
                let doc = xmlDoc.GetExpandedXmlText(true, includeEnv)
                capturingLogger.LogDebug("addMember(id={Id},xmlDoc={XmlDoc}): doc → {Doc}", id, xmlDoc, doc)
                members <- (id, doc) :: members

        let doVal (v: Val) = addMember v.XmlDocSig v.XmlDoc

        let doField (rf: RecdField) = addMember rf.XmlDocSig rf.XmlDoc

        let doUnionCase (uc: UnionCase) =
            capturingLogger.LogDebug(">>> Entering doUnionCase(uc={Uc})", uc)
            addMember uc.XmlDocSig uc.XmlDoc

            capturingLogger.LogDebug("<<< Exiting doUnionCase(uc={Uc})", uc)
            for field in uc.RecdFieldsArray do
                addMember field.XmlDocSig field.XmlDoc

        let doTycon (tc: Tycon) =
            capturingLogger.LogDebug(">>> Entering doTycon(tc={Tc})", tc)
            addMember tc.XmlDocSig tc.XmlDoc

            for vref in tc.MembersOfFSharpTyconSorted do
                if not (ComputeUseMethodImpl g vref.Deref) then
                    doVal vref.Deref

            for uc in tc.UnionCasesArray do
                capturingLogger.LogDebug("<<< Exiting doTycon(tc={Tc})", tc)
                doUnionCase uc

            for rf in tc.AllFieldsArray do
                doField rf

        let modulMember (m: ModuleOrNamespace) = addMember m.XmlDocSig m.XmlDoc

        let rec doModule (mspec: ModuleOrNamespace) =
            capturingLogger.LogDebug(">>> Entering doModule(mspec={Mspec})", mspec)
            let mtype = mspec.ModuleOrNamespaceType

            capturingLogger.LogDebug("<<< Exiting doModule(mspec={Mspec})", mspec)
            if mspec.IsModule then
                modulMember mspec

            let vals =
                mtype.AllValsAndMembers
                |> Seq.toList
                |> List.filter (fun x -> not x.IsCompilerGenerated)
                |> List.filter (fun x -> x.MemberInfo.IsNone || x.IsExtensionMember)

            List.iter doModule mtype.ModuleAndNamespaceDefinitions
            List.iter doTycon mtype.ExceptionDefinitions
            List.iter doVal vals
            List.iter doTycon mtype.TypeDefinitions

        doModule generatedCcu.Contents

        use os = FileSystem.OpenFileForWriteShim(xmlFile, FileMode.Create).GetWriter()

        fprintfn os "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
        fprintfn os "<doc>"
        fprintfn os "<assembly><name>%s</name></assembly>" assemblyName
        fprintfn os "<members>"

        for nm, doc in members do
            fprintfn os "<member name=\"%s\">" nm
            fprintfn os "%s" doc
            fprintfn os "</member>"

        fprintfn os "</members>"
        fprintfn os "</doc>"
