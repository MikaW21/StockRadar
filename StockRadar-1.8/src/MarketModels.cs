using System;
using System.Collections.Generic;

namespace StockRadar
{
    public partial class MarketReport
    {
        public string BookID {get;set;}
        public MarketRow[] Matches {get;set;}
        public string Error {get;set;}
        public string Now {get;set;}
        public string Latest {get;set;}
        public string Last {get;set;}
        public string Session {get;set;}
        public string StockDate {get;set;}
        public string Source {get;set;}
        public string History {get;set;}
        public int Total {get;set;}
        public int Cached {get;set;}
        public int Received {get;set;}
        public int Done {get;set;}
        public int Fresh {get;set;}
        public int FlowReady {get;set;}
        public int Ready {get;set;}
        public int Failures {get;set;}
        public int DayEvents {get;set;}
        public int PopupCount {get;set;}
        public int Count {get;set;}
        public int Page {get;set;}
        public bool Scanning {get;set;}
        public bool Paused {get;set;}
        public bool Live {get;set;}
        public MarketRows Pulse {get;set;}
        public MarketRow[] Rows {get;set;}
        public MarketEvent[] Events {get;set;}
        public MarketConfig Config {get;set;}
        public MarketBar[] Bars {get;set;}
        public int[] Covered {get;set;}
    }
    public partial class MarketConfig
    {
        public bool Fast {get;set;}
        public bool Sound {get;set;}
        public bool Notify {get;set;}
        public int Period {get;set;}
        public string Source {get;set;}
        public MarketRule[] Rules {get;set;}
    }
    public partial class MarketRule
    {
        public bool ImportedOnly {get;set;}
        public string ID {get;set;}
        public string Kind {get;set;}
        public string Scope {get;set;}
        public string Codes {get;set;}
        public string Mode {get;set;}
        public int N {get;set;}
        public int M {get;set;}
        public int Hold {get;set;}
        public int Cool {get;set;}
        public double Band {get;set;}
        public double Zone {get;set;}
        public double Raise {get;set;}
        public bool Enabled {get;set;}
        public bool Popup {get;set;}
        public bool SkipST {get;set;}
        public bool AllowContinuousLows {get;set;}
    }
    public class MarketRows
    {
        public MarketRow[] Rows {get;set;}
        public string Date {get;set;}
        public int Page {get;set;}
        public int Total {get;set;}
        public int Rising {get;set;}
        public int Falling {get;set;}
        public int Flows {get;set;}
        public int Quotes {get;set;}
        public int KDReady {get;set;}
        public int VolReady {get;set;}
        public string FlowError {get;set;}
        public string FlowLast {get;set;}
        public bool Busy {get;set;}
    }
    public class MarketRow
    {
        public string Code {get;set;}
        public string Name {get;set;}
        public string Board {get;set;}
        public string At {get;set;}
        public string Via {get;set;}
        public string Status {get;set;}
        public double Price {get;set;}
        public double Change {get;set;}
        public double MA {get;set;}
        public double Gap {get;set;}
        public double Amount {get;set;}
        public double Prev {get;set;}
        public double Open {get;set;}
        public double High {get;set;}
        public double Low {get;set;}
        public double MA5 {get;set;}
        public double MA10 {get;set;}
        public string Hist {get;set;}
        public string Through {get;set;}
        public double? VolumeMultiple {get;set;}
        public double? Net {get;set;}
        public string FlowAt {get;set;}
        public string Signal {get;set;}
        public string Detail {get;set;}
        public SignalInfo KD {get;set;}
        public SignalInfo Spike {get;set;}
    }
    public class SignalInfo
    {
        public string Title {get;set;}
        public string Detail {get;set;}
        public double Ratio {get;set;}
    }
    public class MarketEvent
    {
        public string Kind {get;set;}
        public double? Left {get;set;}
        public double? Right {get;set;}
        public string Time {get;set;}
        public string Code {get;set;}
        public string Name {get;set;}
        public string Rule {get;set;}
        public string Source {get;set;}
        public string ID {get;set;}
        public string Detail {get;set;}
        public double Price {get;set;}
    }
    public class MarketBar
    {
        public string Time {get;set;}
        public double Open {get;set;}
        public double Close {get;set;}
        public double High {get;set;}
        public double Low {get;set;}
        public double Volume {get;set;}
    }
}
